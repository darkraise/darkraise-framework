# Darkraise.Git Browse v0.2 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add the read side the Sourced v0.2 browser needs: log filters, a repository watcher, unified diffs with text decoding, blame, trees and blobs, branch/remote/tag/stash/submodule/worktree listings, operation state, a repository scanner, and move the `CommitGraph` control from Sourced into `Darkraise.Win32UI`.

**Architecture:** Every reader is a `public static class` over F0's `GitRunner` and `RepositoryLayout`, parsing machine-readable git output (`diff-tree -p`, `blame --porcelain`, `ls-tree -z`, `for-each-ref` with NUL fields, `worktree list --porcelain -z`); only `OperationStateReader` and `RepositoryScanner` read files directly. `RepositoryWatcher` classifies `FileSystemWatcher` events (or, on network paths, git-dir snapshots taken on a timer) into `RepositoryChangeKind` flags and debounces them through `ChangeDebouncer`, which also implements write suppression. `CommitGraph` is copied from the executed Sourced code with a script that changes the namespace and the two things the framework's compiler and analyzer require. Engine code lives in core `Darkraise` under `src/Darkraise/Git/`, BCL only.

**Tech Stack:** .NET 10 (`net10.0`; Win32UI and tests `net10.0-windows`), C# latest, xUnit 2.9 (`tests/Darkraise.Tests`), `System.Text.Unicode.Utf8`, `CodePagesEncodingProvider`, `FileSystemWatcher`, Git for Windows 2.40+ (2.53.0 on the development machine), `Darkraise.Win32UI` for the control and demo.

**Spec:** `../sourced/docs/superpowers/specs/2026-10-05-sourced-product-design.md`

**Execution:** subagent — `claude --model sonnet --effort high` — darkraise-framework's CLAUDE.md standing rule: "Plans are executed subagent-driven"; two tasks are heavy (Tasks 14 and 16, both concurrency) and sixteen carry Codex executor lines.

**Program:** `../sourced/docs/superpowers/specs/2026-10-05-sourced-product-design.md` — sub-project 1 of 3 — next: Sourced app
**Plan review:** 2026-10-06 — dr-superpowers:judge-opus — executability 17 / coherence 17 / coverage 17 / assumptions 16 (round 2)

> **External executors:** codex

## Global Constraints

- Work happens in `D:\Repositories\Personal\darkraise-framework` on branch `feat/git-browse-v0.2`, created in place from `master` after plans F0 (`feat/git-engine-v0.1a`), F1 (`feat/git-objects-v0.1b`) and F2 have been merged (no worktree: `darkraise-modder` and Sourced reference this repo by relative project path).
- Sourced plan A1 must have been executed before Task 17: its files `../sourced/src/Sourced/Controls/CommitGraph*.cs` and `../sourced/tests/Sourced.Tests/Controls/{CommitGraphGeometryTests,CommitGraphTests,RecordingDrawingContext}.cs` (relative to the framework root) are the source of the move. The Sourced repository is read only: never edit it.
- Core `Darkraise` targets `net10.0`, uses only the .NET BCL, and has `IsAotCompatible=true`: no new `PackageReference` in `src/Darkraise`, no reflection, no `dynamic`; regular expressions use `[GeneratedRegex]`.
- New engine code lives under `src/Darkraise/Git/<Folder>/` with namespace `Darkraise.Git.<Folder>`: this plan adds `Watching`, `Diff`, `Blame`, `Trees`, `Listing`, `State`, `Scanning`, and modifies two files in `Log`. The control moves into `src/Darkraise.Win32UI/Controls/` (namespace `Darkraise.Win32UI.Controls`).
- File-scoped namespaces, nullable enabled, `ArgumentNullException.ThrowIfNull` on public entry points, `CancellationToken cancellationToken = default` as the last parameter, `Async` suffix, `ConfigureAwait(false)` on every await in library code.
- No XML doc comments are required (CS1591 is suppressed). Add a code comment only when the reason is non-obvious.
- Git minimum version at runtime: 2.40. The test suite needs git 2.45+ (`GitTestEnvironment` checks this). The development machine has 2.53.0.
- Tests: `tests/Darkraise.Tests/Git/` with namespace `Darkraise.Tests.Git` for the engine, `tests/Darkraise.Tests/Win32UI/` with namespace `Darkraise.Tests.Win32UI` for the control; xUnit 2.9 (`[Fact]`, `[Theory]`). Git tests run real git through `GitTestEnvironment`'s isolated runner and never read the owner's global or system git config. Control tests never create a window or popup HWND (`*ForTest` seams only) and carry `[Collection("ThemeManager")]` when they touch `ThemeManager`.
- Run tests with `tools/test.sh <filter>` (the filter becomes `FullyQualifiedName~<filter>`). Build with `tools/build.sh --warnings <project>` (without `--warnings` the script hides warning text). `tools/capture.sh` renders demo pages; open the PNGs it prints.
- Format every changed `.cs` file with `csharpier format <files>` before committing (the standalone CLI, not `dotnet csharpier`).
- Commits: `<type>(<scope>): <subject>`, imperative, ≤50 characters, local only. Never push.
- `docs/superpowers/` is git-ignored: this plan file is tracked because it was force-added; `.superpowers/` holds run logs.

## Contracts

All paths are relative to the darkraise-framework root. Program-contract names (`docs/superpowers/specs/2026-10-05-sourced-program-contracts.md` in the Sourced repository, section 3 "F3" and section 5.1) are reproduced exactly; everything else here is internal to this plan.

**Consumed from plan F0** (copied from F0's Contracts; all on `master` before Task 1)
- `Darkraise.Git.Execution`: `public sealed record GitInvocation(string WorkingDirectory, IReadOnlyList<string> Arguments) { bool IsRead = true; ReadOnlyMemory<byte>? StandardInput; IProgress<GitProgress>? Progress; }` (init-only); `public sealed record GitRunResult(IReadOnlyList<string> Arguments, int ExitCode, byte[] StandardOutput, string StandardError, TimeSpan Duration) { bool Success; string OutputText; }` (`OutputText` is UTF-8); `public sealed class GitCommandException(GitRunResult result) : Exception { GitRunResult Result; }`; `public sealed class GitRunner { GitProcess Start(GitInvocation invocation, CancellationToken cancellationToken = default); Task<GitRunResult> RunAsync(GitInvocation invocation, CancellationToken cancellationToken = default); }`. Every run gets `--no-pager -c core.quotepath=off -c color.ui=never -c i18n.logOutputEncoding=utf-8`; reads set `GIT_OPTIONAL_LOCKS=0`.
- `Darkraise.Git.Layout`: `public sealed record RepositoryLayout(string? WorkTree, string GitDir, string CommonDir, bool IsBare, bool IsLinkedWorktree, bool IsSubmodule, ObjectFormat ObjectFormat, RefStorage RefStorage) { string CommandDirectory => WorkTree ?? GitDir; }` (absolute Windows paths without a trailing separator); `public static class RepositoryLocator { static Task<RepositoryOpenResult> OpenAsync(GitRunner runner, string path, CancellationToken cancellationToken = default); }`; `RepositoryOpenResult { RepositoryLayout? Layout; bool Success; string? Message; }`.
- `Darkraise.Git.Log`: `public sealed record GitSignature(string Name, string Email, DateTimeOffset When)`; `public sealed record CommitInfo(string Sha, IReadOnlyList<string> Parents, GitSignature Author, GitSignature Committer, string Subject)`; `public sealed record LogQuery(IReadOnlyList<string> Revisions, int? MaxCount = null) { static LogQuery AllRefs(RefSnapshot refs); }`; `public static class GitLog { static IAsyncEnumerable<CommitInfo> ReadAsync(GitRunner runner, RepositoryLayout layout, LogQuery query, CancellationToken cancellationToken = default); }`; `public enum ChangeKind { Added, Modified, Deleted, Renamed, Copied, TypeChanged, Unmerged, Unknown }`; `public sealed record FileChange(ChangeKind Kind, string Path, string? OldPath = null, int? Similarity = null)`; `internal static class NameStatusParser { static IReadOnlyList<FileChange> Parse(ReadOnlySpan<byte> output); }` (for `diff-tree -r -z --name-status -M`; a rename's `Path` is the new path and `OldPath` the old one).
- `Darkraise.Git.Graph`: `public sealed record GraphRow(int Lane, int Color, IReadOnlyList<GraphEdge> Edges, int LaneCount)`; `public sealed class LaneLayoutBuilder { static IReadOnlyList<GraphRow> Compute(IEnumerable<(string Sha, IReadOnlyList<string> Parents)> commits); }`.
- `tests/Darkraise.Tests/Git/GitTestEnvironment.cs`: `internal sealed class GitTestEnvironment : IDisposable { string Root; string Home; GitRunner Runner; string CreateDirectory(string relativePath); Task<string> GitAsync(string workingDirectory, params string[] arguments); Task<string> InitRepositoryAsync(string name, params string[] initArguments); Task<string> CommitFileAsync(string repository, string relativePath, string content, string message, params string[] commitArguments); void Dispose(); internal static void DeleteDirectory(string path); }` — `GitAsync` runs as a write, throws `InvalidOperationException` with stderr on a non-zero exit and returns stdout without trailing newlines; `CommitFileAsync` writes UTF-8 without a BOM and returns the new HEAD SHA; repositories start on `main`; the isolated runner sets `core.autocrlf=false` and `protocol.file.allow=always`. This plan does not modify it.

**`src/Darkraise/Git/Log/CommitInfo.cs`, `GitLog.cs`** (Task 1; program contract F3)
- `LogQuery` gains init-only `IReadOnlyList<string> Paths = []`, `bool Follow`, `string? MessagePattern`, `string? AuthorPattern`, `bool FirstParent`. `GitLog` maps them to `--first-parent`, `--follow` (else `--no-follow`, overriding `log.follow`), `--grep=<p>`, `--author=<p>`, `--basic-regexp -i` (when either pattern is set, overriding `grep.patternType`) and `-- :(literal)<path>...`. `Follow` with other than exactly one path throws `ArgumentException` when enumeration starts. `CommitInfo.Parents` stays the real parents: with a path filter or `FirstParent`, a parent may be a commit the stream never yields.

**`src/Darkraise/Git/Diff/TextDecoding.cs`** (Task 2; program contract F3)
- `public static class TextDecoding { static string Decode(ReadOnlySpan<byte> bytes, string? workingTreeEncoding = null); static bool LooksBinary(ReadOnlySpan<byte> bytes); internal const int BinarySniffLength = 8000; internal static int DefaultFallbackCodePage { get; } internal static string Decode(ReadOnlySpan<byte> bytes, string? workingTreeEncoding, int fallbackCodePage); internal static Encoding Fallback(int codePage); internal static bool TryDetectBom(ReadOnlySpan<byte> bytes, out Encoding encoding, out int length); }` — order: byte-order mark, then the `working-tree-encoding` name (iconv spelling, `-BOM` suffix allowed), then UTF-8 when valid, else the fallback code page (the current culture's ANSI code page, 1252 when that is UTF-8); `LooksBinary` is git's rule (a NUL in the first 8000 bytes) except that UTF-16/UTF-32 text with a byte-order mark is never binary.

**`src/Darkraise/Git/Diff/FileDiff.cs`, `GitQuotedPath.cs`** (Task 3; program contract F3 for the public types)
- `public enum DiffLineKind { Context, Added, Deleted, NoNewlineMarker }`; `public sealed record DiffLine(DiffLineKind Kind, int? OldLine, int? NewLine, string Text)`; `public sealed record DiffHunk(int OldStart, int OldCount, int NewStart, int NewCount, string Header, IReadOnlyList<DiffLine> Lines)`; `public sealed record FileDiff(string? OldPath, string? NewPath, ChangeKind Kind, bool IsBinary, string? OldMode, string? NewMode, int? Similarity, IReadOnlyList<DiffHunk> Hunks, bool IsTruncated)`; `public sealed record DiffOptions { int ContextLines = 3; bool IgnoreWhitespace; int MaxLines = 5000; int MaxBytes = 1_048_576; }` (init-only)
- `internal static class GitQuotedPath { static bool TryUnquote(ReadOnlySpan<byte> input, out string value, out int consumed); static string Read(ReadOnlySpan<byte> text); }` — C-style unquoting (`\a \b \t \n \v \f \r \" \\` and three-digit octal bytes, decoded as UTF-8)

**`src/Darkraise/Git/Diff/UnifiedDiffParser.cs`** (Task 4; program contract F3)
- `public static class UnifiedDiffParser { static IReadOnlyList<FileDiff> Parse(ReadOnlySpan<byte> output, DiffOptions options); internal static IReadOnlyList<FileDiff> Parse(ReadOnlySpan<byte> output, DiffOptions options, int fallbackCodePage); }`
- Semantics: `DiffLine.Text` excludes the marker character and the `\n` but keeps a trailing `\r`; a no-newline marker's text is `No newline at end of file` with both line numbers null; `DiffHunk.Header` is the whole `@@` line; paths come from `rename`/`copy` lines, then `---`/`+++` (trailing tab stripped, `/dev/null` meaning none), then the `diff --git` names; `Added` has a null `OldPath`, `Deleted` a null `NewPath`; modes come from `old mode`/`new mode`/`new file mode`/`deleted file mode`, else from the `index` line; a deletion followed by an addition of the same path becomes one `TypeChanged` entry with both hunk lists, the limits applying to the two sections together; a file whose content lines exceed `MaxLines` or whose section exceeds `MaxBytes` bytes has `IsTruncated = true` and no hunks; one encoding per file (UTF-8 when every line is valid UTF-8, else the fallback code page)

**`src/Darkraise/Git/Diff/GitDiff.cs`** (Task 5; program contract F3)
- `public static class GitDiff { static Task<FileDiff?> ReadCommitFileAsync(GitRunner runner, RepositoryLayout layout, CommitInfo commit, string path, DiffOptions options, CancellationToken cancellationToken = default); static Task<IReadOnlyList<FileDiff>> ReadCommitAsync(GitRunner runner, RepositoryLayout layout, CommitInfo commit, DiffOptions options, CancellationToken cancellationToken = default); static Task<IReadOnlyList<FileDiff>> ReadRangeAsync(GitRunner runner, RepositoryLayout layout, string fromRevision, string toRevision, DiffOptions options, CancellationToken cancellationToken = default); internal static string[] PatchArguments(DiffOptions options); }` — `diff-tree -r -p -M --no-color -U<n> [-w]`; commits against their first parent (root commits with `--root`); `ReadCommitFileAsync` returns null for a path the commit did not change, keeps rename detection by passing both paths, and returns a hunk-less entry when `-w` leaves git nothing to print; throws `GitCommandException` when git fails

**`src/Darkraise/Git/Blame/GitBlame.cs`** (Task 6; program contract F3)
- `public sealed record BlameLine(int LineNumber, string Sha, GitSignature Author, string Summary, string Text)`; `public static class GitBlame { static Task<IReadOnlyList<BlameLine>> ReadAsync(GitRunner runner, RepositoryLayout layout, string path, string revision = "HEAD", CancellationToken cancellationToken = default); }`; `internal static class BlamePorcelainParser { static IReadOnlyList<BlameLine> Parse(ReadOnlySpan<byte> output, int fallbackCodePage); }` — mailmap applied (git's own), a trailing `\r` stripped from `Text`

**`src/Darkraise/Git/Trees/GitTree.cs`** (Task 7; program contract F3)
- `public enum GitObjectKind { Blob, Tree, Commit }`; `public sealed record TreeEntry(string Mode, GitObjectKind Kind, string Sha, string Path, long? Size)`; `public static class GitTree { static Task<IReadOnlyList<TreeEntry>> ListAsync(GitRunner runner, RepositoryLayout layout, string revision, string? path = null, bool recursive = false, CancellationToken cancellationToken = default); static Task<byte[]> ReadBlobAsync(GitRunner runner, RepositoryLayout layout, string revision, string path, CancellationToken cancellationToken = default); internal static IReadOnlyList<TreeEntry> Parse(ReadOnlySpan<byte> output); }` — `path` names a directory (entries keep paths from the root; a missing directory gives an empty list); `recursive` lists files and submodules only; `Size` is null for trees and submodules; `ReadBlobAsync` returns raw bytes (no filters)

**`src/Darkraise/Git/Listing/BranchListing.cs`** (Task 8; program contract F3 for the public types)
- `public sealed record BranchInfo(string Name, string FullName, bool IsRemote, bool IsHead, string Sha, string? Upstream, int Ahead, int Behind, bool UpstreamGone, string? WorktreePath)`; `public sealed record RemoteInfo(string Name, string? FetchUrl, string? PushUrl)`
- `public static partial class GitListing { static Task<IReadOnlyList<BranchInfo>> BranchesAsync(GitRunner runner, RepositoryLayout layout, CancellationToken cancellationToken = default); static Task<IReadOnlyList<RemoteInfo>> RemotesAsync(GitRunner runner, RepositoryLayout layout, CancellationToken cancellationToken = default); internal static IReadOnlyList<BranchInfo> ParseBranches(string output); internal static (int Ahead, int Behind, bool Gone) ParseTrack(string track); internal static IReadOnlyList<RemoteInfo> ParseRemotes(string output); }`
- Private helpers shared by every `GitListing` part (Tasks 9 and 10 call them): `private static string ShortName(string fullName)` (strips `refs/heads/` or `refs/remotes/`), `private static string NormalizePath(string path)` (`Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))`), `private static Task<string> ReadTextAsync(GitRunner runner, RepositoryLayout layout, IReadOnlyList<string> arguments, CancellationToken cancellationToken)` (runs in `CommandDirectory`, throws `GitCommandException` on failure, returns `OutputText`)
- Branch semantics: local branches (`refs/heads`) then remote ones (`refs/remotes`), ordered by full name; symbolic refs such as `origin/HEAD` skipped; `Name` is `main` or `origin/main`; `Upstream` is short (`origin/main`); `WorktreePath` is set for a branch checked out in any worktree, the current one included

**`src/Darkraise/Git/Listing/TagListing.cs`** (Task 9; program contract F3 for the public types)
- `public sealed record TagInfo(string Name, string Sha, string CommitSha, string? Message, GitSignature? Tagger)`; `public sealed record StashInfo(int Index, string Sha, string Message, DateTimeOffset When)`
- `GitListing` gains `static Task<IReadOnlyList<TagInfo>> TagsAsync(...)`, `static Task<IReadOnlyList<StashInfo>> StashesAsync(...)` (same parameters as above), `internal static List<TagInfo> ParseTags(string output, out List<int> unpeeled)`, `internal static Task PeelAsync(GitRunner runner, RepositoryLayout layout, List<TagInfo> tags, IReadOnlyList<int> unpeeled, CancellationToken cancellationToken)` (one `rev-parse <sha>^{}` for the tags whose peeled object is still a tag), `internal static IReadOnlyList<StashInfo> ParseStashes(string output)` (`stash list` runs with `--no-show-signature`) — a lightweight tag has `Sha == CommitSha` and null `Message`/`Tagger`; an annotated tag's `Sha` is the tag object and `CommitSha` the fully peeled object; `Message` is the subject, plus a blank line and the body when there is one; stashes newest first (`Index` 0 first), `When` is the stash commit's committer date

**`src/Darkraise/Git/Listing/StructureListing.cs`** (Task 10; program contract F3 for the public types)
- `public enum SubmoduleState { Current, NotInitialized, Modified, Conflicted }`; `public sealed record SubmoduleInfo(string Path, string Name, string? Url, string Sha, SubmoduleState State)`; `public sealed record WorktreeInfo(string Path, string? Head, string? Branch, bool IsMain, bool IsBare, bool IsDetached, bool IsLocked, bool IsPrunable)`
- `GitListing` gains `static Task<IReadOnlyList<SubmoduleInfo>> SubmodulesAsync(...)`, `static Task<IReadOnlyList<WorktreeInfo>> WorktreesAsync(...)`, `internal static IReadOnlyList<(string Name, string Path, string? Url)> ParseGitmodules(string output)`, `internal static IReadOnlyList<SubmoduleInfo> ParseSubmoduleStatus(string output, IReadOnlyList<(string Name, string Path, string? Url)> declared)`, `internal static IReadOnlyList<WorktreeInfo> ParseWorktrees(string output)` — submodules come from `.gitmodules` plus `git submodule status` (none for a bare repository or without `.gitmodules`); `Url` is the `.gitmodules` value; `Sha` is what `submodule status` prints; worktrees list the main one first, `Branch` short, `Head` null when unborn or bare

**`src/Darkraise/Git/State/OperationStateReader.cs`** (Task 11; program contract F3)
- `public enum OperationKind { None, Merge, Rebase, CherryPick, Revert, Bisect }`; `public sealed record OperationState(OperationKind Kind, int? Step, int? Total, string? StoppedAt, string? Onto, string? HeadName)`; `public static class OperationStateReader { static OperationState Read(RepositoryLayout layout); }` — files in the per-worktree git dir only, first match wins: `rebase-merge/` (Step `msgnum`, Total `end`, StoppedAt `stopped-sha`, Onto `onto`, HeadName from `head-name`), `rebase-apply/` without `applying` (Step `next`, Total `last`, StoppedAt `original-commit`), `MERGE_HEAD`, `CHERRY_PICK_HEAD`, `REVERT_HEAD` (StoppedAt is the file's SHA), `sequencer/todo` whose first line is `pick`/`revert`, `BISECT_LOG` or `BISECT_START` (HeadName from `BISECT_START`, null when it holds a commit id because bisect started on a detached HEAD); HeadName is short (`topic`) and null for a detached HEAD; `git am` sessions report `None`

**`src/Darkraise/Git/Scanning/RepositoryScanner.cs`** (Task 12; program contract F3)
- `public static class RepositoryScanner { static IAsyncEnumerable<string> ScanAsync(string root, int maxDepth = 4, CancellationToken cancellationToken = default); }` — breadth-first, children in ordinal-ignore-case order; yields directories holding a `.git` directory with `HEAD` or a `.git` file starting `gitdir:`; does not descend into a repository it yields; skips `node_modules`, `bin`, `obj`, names starting with `.`, hidden or system folders, and reparse points; the root has depth 0; `maxDepth < 0` throws `ArgumentOutOfRangeException`

**`src/Darkraise/Git/Watching/RepositoryChange.cs`, `RepositoryChangeClassifier.cs`** (Task 13; program contract F3 for the public types)
- `[Flags] public enum RepositoryChangeKind { None = 0, Refs = 1, Head = 2, Index = 4, WorkingTree = 8, Config = 16, OperationState = 32, Objects = 64, Full = 128 }`; `public sealed class RepositoryChangedEventArgs(RepositoryChangeKind kinds) : EventArgs { RepositoryChangeKind Kinds { get; } }`; `public sealed record RepositoryWatcherOptions { TimeSpan Debounce = 300 ms; TimeSpan PollingInterval = 5 s; }` (init-only)
- `internal static class RepositoryChangeClassifier { static RepositoryChangeKind Classify(RepositoryLayout layout, string fullPath); static IReadOnlyList<string> WatchRoots(RepositoryLayout layout); static bool RequiresPolling(RepositoryLayout layout); static bool IsNetworkPath(string path, Func<string, DriveType>? driveType = null); }` (`driveType` defaults to `DriveInfo`; worktree administration files `worktrees/<name>`, `HEAD`, `locked` and `gitdir` count as `Refs`) — the rule table is the one tested in Task 13

**`src/Darkraise/Git/Watching/ChangeDebouncer.cs`** (Task 14)
- `internal sealed class ChangeDebouncer(TimeSpan debounce, Action<RepositoryChangeKind> report) : IDisposable { const int MaxDelayFactor = 10; void Add(RepositoryChangeKind kinds); IDisposable Suppress(); void Dispose(); }` — reports the OR of pending kinds once no change has arrived for `debounce`, or `debounce * 10` after the first pending change, whichever is first, on a thread-pool thread; `Suppress` and `Dispose` wait for a report in flight, and no report starts after either has returned (so a report handler must not block on a thread that calls them); while any suppression is open, changes are dropped and pending ones cleared; closing the last one reports one `Full` through the same debounce; disposing a suppression twice counts once; `Suppress` after `Dispose` throws `ObjectDisposedException`; nothing is reported after `Dispose`

**`src/Darkraise/Git/Watching/GitDirSnapshot.cs`** (Task 15)
- `internal sealed class GitDirSnapshot { static GitDirSnapshot Capture(RepositoryLayout layout); RepositoryChangeKind Compare(GitDirSnapshot newer); }` — one fingerprint (path, length, last write time) per kind among `Head`, `Index`, `Config`, `Refs`, `OperationState`, `Objects`; `Refs` covers loose refs, `packed-refs`, reftable files, `FETCH_HEAD`, `ORIG_HEAD`, the stash and HEAD reflogs, and each worktree's `HEAD`, `locked` and `gitdir`; `*.lock` files and `objects/pack/tmp_*` are left out; `Compare` returns the kinds whose fingerprints differ

**`src/Darkraise/Git/Watching/RepositoryWatcher.cs`** (Task 16; program contract F3)
- `public sealed class RepositoryWatcher : IDisposable { RepositoryWatcher(RepositoryLayout layout, RepositoryWatcherOptions? options = null); event EventHandler<RepositoryChangedEventArgs>? Changed; IDisposable SuppressDuringWrite(); void Start(); void Dispose(); internal RepositoryWatcher(RepositoryLayout layout, RepositoryWatcherOptions? options, bool forcePolling); internal IReadOnlyList<string> Roots { get; } internal bool UsesPolling { get; } internal void NotifyForTest(string fullPath); internal void OverflowForTest(); }` — `Changed` is raised on a thread-pool thread, each handler called separately so a throwing one is ignored without starving the others; `Start` watches all roots or none (a root that fails undoes the others and rethrows, and `Start` can be called again), is idempotent once it has succeeded, and throws `ObjectDisposedException` after `Dispose`; options are validated in the constructor (`Debounce >= 0`, `PollingInterval > 0`)

**`src/Darkraise.Win32UI/Controls/CommitGraphRow.cs`, `CommitGraphGeometry.cs`, `CommitGraph.cs`** (Task 17; program contracts 5.1, moved from Sourced plan A1)
- Public API exactly as program contracts 5.1: `public enum RefBadgeKind { LocalBranch, CurrentBranch, RemoteBranch, Tag, Stash, Worktree, Head }`; `public sealed record RefBadge(string Text, RefBadgeKind Kind, int Color)`; `public sealed record CommitGraphRow(string Sha, string ShortSha, string Subject, string Author, DateTimeOffset When, GraphRow Graph, IReadOnlyList<RefBadge> Refs, bool IsHead)`; `public sealed class CommitGraphRowEventArgs(int index) : EventArgs { int Index { get; } }`; `public sealed class CommitGraph : Control { IReadOnlyList<CommitGraphRow> Rows { get; set; } void AppendRows(IReadOnlyList<CommitGraphRow> rows); int SelectedIndex { get; set; } event EventHandler? SelectionChanged; event EventHandler<CommitGraphRowEventArgs>? RowActivated; event EventHandler<CommitGraphRowEventArgs>? ContextMenuRequested; float RowHeight (22); float LaneWidth (14); float AuthorColumnWidth (130); float ShaColumnWidth (74); float DateColumnWidth (120); Func<int, Color>? LaneColor; void ScrollToIndex(int index); }`, plus A1's internal `CommitGraphGeometry` and the test seams `ScrollOffset`, `PaintForTest`, `MouseDownForTest`, `MouseDoubleClickForTest`, `KeyDownForTest`, `MouseWheelForTest`
- `tests/Darkraise.Tests/Win32UI/CommitGraphRecorder.cs`: A1's `RecordingDrawingContext` and `RecordingPathBuilder`, renamed `CommitGraphRecorder` and `CommitGraphPathRecorder` because `Darkraise.Tests.Win32UI.RecordingDrawingContext` already exists

**`samples/Darkraise.Win32UIDemo/Demos/CommitGraphDemos.cs`** (Task 18)
- `internal static class CommitGraphDemos { static IEnumerable<ComponentDemos.Entry> Entries(); }` — one sidebar page named `CommitGraph`, registered in `ComponentDemos.All`

## Assumptions (evidence)

- Git 2.53.0.windows.2 is installed (`git --version`, run 2026-10-05). .NET SDK 10.0.401; csharpier 1.2.6.
- **Every code block in this plan was compiled and run on 2026-10-05** in a scratch copy outside every repository: darkraise-framework `master` (`96bb0ad4`) exported with `git archive`, the old `src/Darkraise/Git/*.cs` removed and `GitConfigFile` re-schemed as F0 Tasks 14-15 do, and F0's engine and test files extracted verbatim from the F0 plan's code blocks; A1's `CommitGraph` files were extracted the same way from the A1 plan into a sibling `sourced` folder, standing in for A1's executed code. The plan's code blocks are generated from the scratch files, not retyped, after `csharpier format`. Results: every task's expected count below is what that run printed; `tools/test.sh Darkraise.Tests.Git` passed 278 with 1 skipped (F0's 93 plus this plan's 185) and `tools/test.sh Darkraise.Tests.Win32UI.CommitGraph` passed 55, both through the real `Darkraise.Tests` project (so no type name collides with the existing suite); `tools/build.sh --warnings src/Darkraise.Win32UI/Darkraise.Win32UI.csproj` (which also builds core) listed no warning in any file this plan adds. F1 and F2 were not in the scratch copy: neither touches a file this plan changes except possibly `CommitInfo.cs`/`GitLog.cs`, which Task 1 checks.
- The timing-dependent suites (`ChangeDebouncerTests`, `GitDirSnapshotTests`, `RepositoryWatcherTests`, 25 tests after the review fixes) passed three consecutive runs after the last change (2026-10-06), and the first version passed five consecutive runs (2026-10-05). Mutation checks, same scratch: setting the maximum delay to one day fails `A_stream_that_never_goes_quiet_is_still_reported`; dropping the `*.lock` ignore rule fails `Lock_files_and_visual_studio_state_are_ignored` (after it was changed to use a ref lock: an `index.lock` is classified `None` with or without the rule, so the first version of that test could not fail). After review round 1 (2026-10-06): taking the report out of the debouncer's dispatch lock fails both in-flight report tests; going back to one multicast `try` fails the two-handler test; leaving the started watchers in place after a failed root fails the retry test; the type-change, older-stash, `tmp_` branch, worktree-lock, detached-bisect and repository-config tests each assert a result the pre-fix code could not produce (reasoned from that code and the probes above, not run as mutations).
- `git log` probes (2026-10-05 and 2026-10-06): with `log.follow=true` a single-path log follows renames unless `--no-follow` is given, and `grep.patternType=fixed` makes `f.ature` match nothing unless `--basic-regexp` is given; with a pathspec, `%P` lists the real parents unless `--parents` is given, and `--follow` never rewrites them; `--follow` with two pathspecs exits 128 with "--follow requires exactly one pathspec"; `--grep` with `--author` requires both to match, and `-i` applies to both; `:(literal)` pathspecs work with `--follow`. Decision: `GitLog` keeps the real parents so `GitCommitDetails` and `GitDiff`, which diff against `Parents[0]`, stay correct for a commit picked from a filtered list. Consequence for Sourced plan A2: a filtered or first-parent stream cannot be laid out with `LaneLayoutBuilder` as is (it opens lanes for parents that never arrive); show it as a list, or pass only parents present in the stream (first parent only for `FirstParent`).
- Patch format probes (2026-10-05): `diff-tree -p` puts a tab after a `---`/`+++` name that contains a space; with `core.quotepath=off` non-ASCII names are raw UTF-8 while names holding `"`, a tab or a backslash are C-quoted in every header (`diff --git`, `rename from`, `---`); a 100% rename or copy has no `index` line and no hunks; a mode-only change has only `old mode`/`new mode`; an empty new file has no `---`/`+++`; a binary file prints `Binary files a/x and b/y differ` (or `/dev/null`); a file-to-symlink change prints a deletion then an addition of the same path; a gitlink prints `+Subproject commit <sha>`; `diff-tree -p -w` prints nothing at all for a whitespace-only change. Windows itself cannot hold `"` in a file name and fast-import rejects backslashes and newlines in paths (2026-10-05), so quoted names are covered by parser tests over recorded output and by a fast-import probe with `core.protectNTFS=false`.
- `-z` was decided against for patches: it changes only the `--raw`/`--name-status` sections, not the `diff --git` and `---` headers of a patch. Commit and range diffs use the `diff-tree` plumbing command, which ignores `diff.noprefix`, `diff.mnemonicPrefix`, `diff.external`, textconv drivers, `diff.submodule=log` and `diff.orderFile`, all of which would change the patch the parser expects.
- `working-tree-encoding`: git stores such files as UTF-8 in the repository, so `diff-tree` output and `cat-file blob` bytes are UTF-8 already; the attribute matters only for bytes read from the work tree (plan F4's working-tree diffs). `TextDecoding.Decode` takes it as a parameter for that use. `Encoding.GetEncoding("UTF-16LE")`, `"UTF-16BE"`, `"SHIFT_JIS"` and `"ISO-8859-1"` resolve with `CodePagesEncodingProvider` registered (Task 2's tests, 2026-10-05).
- Known limitation for plan F4: a non-UTF-8 file is decoded with a code page, so rebuilding a patch from `DiffLine.Text` must re-encode with the same code page; bytes that code page cannot represent do not round-trip. `PartialPatchBuilder.CanPartiallyApply` (F4) is the place to refuse such files.
- `blame --porcelain` (probe, 2026-10-05): applies `.mailmap`; prints a commit's `author`/`summary` block only the first time the commit appears; a header carries a group size only on the first line of each group; `filename` is not repeated on every group.
- `ls-tree` (probe, 2026-10-05): `-l` pads the size column with spaces and prints `-` for trees and gitlinks; a path ending in `/` lists that directory's entries with full paths; `-r` lists blobs and gitlinks only; glob characters in the path are literal; a missing directory exits 0 with no output; `--end-of-options` is accepted. `cat-file blob <rev>:<path>` exits 128 for a missing path.
- `for-each-ref` (probe, 2026-10-05): `%(upstream:track,nobracket)` prints `ahead N`, `behind N`, `ahead N, behind M`, `gone` or nothing; `%(worktreepath)` is set for the branch of every worktree, the main one included, with forward slashes; `%(symref)` marks `origin/HEAD`; with git 2.53, `%(*objectname)` of a tag pointing at a tag is the final commit. The installed documentation says the `*` prefix gives "the peeled object", but older releases peeled one level, so `TagsAsync` peels any remaining tag with one `rev-parse <sha>^{}` call; that branch is covered by a parser test only (unverified against git 2.40-2.4x, which is not installed).
- `stash list -z --format=%gd%x00%H%x00%cI%x00%gs` prints four NUL-terminated fields per stash, newest first (probe, 2026-10-05). `remote -v` prints `<name>\t` with no suffix for a remote that has no URL (probe, 2026-10-05).
- `submodule status` (probe, 2026-10-05): `-` for a submodule that is not initialized, `+` with ` (<describe>)` appended when the checked-out commit differs, a space when current, `U` with an all-zero SHA for a conflicted gitlink (Task 10's merge test); paths with spaces are printed raw, so they are matched against the `.gitmodules` paths. `worktree list --porcelain -z` (probe, 2026-10-05) lists the main worktree first and linked ones in the order of their admin directory names, not creation order.
- Operation-state files (probe, 2026-10-05): a conflicted `rebase` (merge backend) leaves `rebase-merge/msgnum`, `end`, `onto`, `head-name`, `stopped-sha`; `rebase --apply` leaves `rebase-apply/next`, `last`, `onto`, `head-name`, `original-commit` and a `rebasing` file; `git am` leaves `rebase-apply/applying`; a multi-commit cherry-pick stopped on a conflict has `CHERRY_PICK_HEAD` and `sequencer/todo` starting with the stopped `pick` line, and no `sequencer/done`, so no step count can be derived for cherry-pick or revert; a merge leaves `MERGE_HEAD`; `bisect start` writes `BISECT_START` (the starting branch) and `BISECT_LOG`.
- Watcher rule decisions: `*.lock` is ignored only inside git dirs (a work tree's `yarn.lock` is real content); a directory's own `Changed` notice is skipped because the entry inside it reports itself (without this, creating `refs/heads/x.lock` reports `Refs` through its parent directory); floods are capped at ten debounce intervals so a build that writes continuously still refreshes; polling mode reports `WorkingTree` on every poll because a network work tree cannot be fingerprinted cheaply; mapped network drives poll too (`DriveType.Network`, not testable here). `Changed` runs on a thread-pool thread, and a throwing handler is swallowed because an exception on a timer thread would end the process.
- `CommitGraph` move, decided here. (1) Every `Control` hook the control overrides is `protected internal virtual` (`src/Darkraise.Win32UI/Controls/Control.cs:899,1287-1304,1340-1342,1391`), so inside `Darkraise.Win32UI` the 11 overrides must read `protected internal override` (CS0507 otherwise; A1 wrote `protected override` because it compiled outside the framework). (2) DRUI020 (an error for `src/Darkraise.Win32UI/Controls/**`) rejects six geometry constants, `TextGap` and two corner radii (scratch build, 2026-10-05); the move adds the framework's sanctioned exemptions (`[ThemeExempt]` on the pure geometry class and on `TextGap`, `#pragma warning disable DRUI020` around the two radius statements, per `src/Darkraise.Win32UI/Theming/ThemeExemptAttribute.cs`) instead of retokenizing, which would change the geometry A1's tests pin. (3) The control already falls back to `ThemeTokens.ChartColors` when `LaneColor` is null and has no `Sourced.Theming` dependency, so no palette change is needed. (4) csharpier (print width 130) re-wraps a few lines A1 wrapped differently. None of this changes the public API of contracts 5.1; it does contradict "namespace change only", which is reported as a contract amendment request.
- Adjacent hazard, outside this plan: once this branch is merged, Sourced (which references the framework by project) has `RefBadgeKind`, `RefBadge`, `CommitGraphRow`, `CommitGraphRowEventArgs` and `CommitGraph` in both `Sourced.Controls` and `Darkraise.Win32UI.Controls`; any Sourced file that imports both namespaces stops compiling (CS0104) until plan A2 deletes its copies, which the program order (A2 needs F3 merged) implies but does not state.
- The demo page was rendered with `tools/capture.sh --mode dark,light CommitGraph` in the scratch copy (2026-10-05): both PNGs show lanes, hollow merge dots, curved lane changes, the HEAD/main/feature/stash/tag badges, avatars, SHAs and dates.
- `git bisect start` on a detached HEAD writes the commit id to `BISECT_START` (probe, 2026-10-06).
- Plan review round 1 (Codex `gpt-6-astra / xhigh`, `.superpowers/sdd/2026-10-05-darkraise-git-browse-v0.2/plan-review-round-1.json`): scores 16/15/17/15, 1 Critical and 15 Important. The Critical (a report could start after `Suppress` or `Dispose` returned) is fixed by the dispatch lock in Task 14, with two deterministic tests that hold a report in flight. Fixed in place: `--no-follow`/`--basic-regexp` (Task 1), type-change limits across both sections (Task 4), a testable peel step and `--no-show-signature` for stashes (Task 9), detached bisect (Task 11), worktree administration paths and a drive-type seam for mapped drives (Task 13), reflogs and the `tmp_` scope in the snapshot (Task 15), transactional `Start` and per-handler isolation (Task 16). Rejected, with reasons: (1) amend the shared contract before Task 17: this planner cannot edit the program contracts; the deviation is limited to compiler and analyzer requirements, keeps the public API, and goes to the controller as a contract amendment request. (2) Strengthen A1's offscreen paint test: Task 17 moves A1's tests unchanged; that test is a Direct2D smoke check, and the 17 recorder-based `CommitGraphTests` assert what is painted. (3) Add a Sourced handoff gate: this plan may not edit Sourced; the collision is recorded above and reported to the controller for plan A2. (4) Replace `tools/test.sh`'s process cleanup: the script is the repository's mandated runner (CLAUDE.md), used unchanged by plans F0 and F1, and changing it is outside this plan. Round-1 assumptions scored 15 and coherence 15 (passing band); no later round was run, because later rounds need a ruling seat this planner cannot dispatch.
- `plan-lint` may warn that the Execution line disputes the majority rule (2 of 19 tasks are heavy); the subagent mode follows the repository's standing rule quoted on the Execution line, as plans F0 and F1 do.

## Task index

1. Log filters
2. Text decoding
3. Diff model and quoted paths
4. Unified diff parser
5. Commit and range diffs
6. Blame
7. Trees and blobs
8. Branch and remote listings
9. Tag and stash listings
10. Submodule and worktree listings
11. Operation state reader
12. Repository scanner
13. Change kinds and path classification
14. Change debouncer and write suppression
15. Git dir snapshot for polling
16. Repository watcher
17. Move CommitGraph into Win32UI
18. CommitGraph demo page
19. Documentation and final verification

---

### Task 1: Log filters

**Files:**
- Modify: `src/Darkraise/Git/Log/CommitInfo.cs` (the `LogQuery` record)
- Modify: `src/Darkraise/Git/Log/GitLog.cs` (`ReadAsync` and a new private `AddFilters`)
- Test: `tests/Darkraise.Tests/Git/GitLogFilterTests.cs`

**Interfaces:**
- Consumes: F0's `LogQuery`, `GitLog`, `CommitInfo`, `RepositoryLocator`, `GitTestEnvironment` (Contracts, "Consumed from plan F0")
- Produces: the `LogQuery` filter properties and their `GitLog` mapping (Contracts, Task 1)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Confirm the prerequisites and create the branch**

Run this as one Bash call. Each check exits before the branch is created:

```bash
cd D:/Repositories/Personal/darkraise-framework || exit 1
test -z "$(git status --porcelain)" || { echo "STOP: the working tree is not clean"; exit 1; }
git switch -q master || exit 1
test -f src/Darkraise/Git/Log/GitLog.cs && test -f src/Darkraise/Git/Log/GitCommitDetails.cs && test -f tests/Darkraise.Tests/Git/GitTestEnvironment.cs \
  || { echo "STOP: F0's code is not on master"; exit 1; }
for branch in feat/git-engine-v0.1a feat/git-objects-v0.1b feat/git-history-v0.1b; do
  if git rev-parse -q --verify "$branch" >/dev/null; then
    git merge-base --is-ancestor "$branch" master || { echo "STOP: $branch is not merged into master"; exit 1; }
  fi
done
git switch -c feat/git-browse-v0.2 master && echo "READY"
```

Expected: `READY`. Any `STOP:` line means stop and report it: the repository's standing rule forbids cutting a branch off a stale `master`.

- [ ] **Step 2: Record the test-suite baseline**

Run both commands as background tasks, one after the other, and wait for each to finish before going on: a test file added mid-run breaks the build, and parallel `tools/test.sh` runs kill each other's test hosts.

```bash
mkdir -p .superpowers/sdd/2026-10-05-darkraise-git-browse-v0.2
tools/test.sh > .superpowers/sdd/2026-10-05-darkraise-git-browse-v0.2/baseline-test.log 2>&1
tools/test.sh Darkraise.Tests.Git > .superpowers/sdd/2026-10-05-darkraise-git-browse-v0.2/baseline-git.log 2>&1
tail -3 .superpowers/sdd/2026-10-05-darkraise-git-browse-v0.2/baseline-git.log
```

Expected: each log ends with a summary. Note the `Passed:` number of the Git log; Task 19 expects exactly 185 more. Failures listed in the full log are pre-existing; Task 19 compares against it.

- [ ] **Step 3: Check whether plan F2 already added the filter properties**

```bash
grep -cE 'public (IReadOnlyList<string> Paths|bool Follow|string\? MessagePattern|string\? AuthorPattern|bool FirstParent) \{ get; init; \}' src/Darkraise/Git/Log/CommitInfo.cs
grep -cE 'AddFilters|"--follow"|"--first-parent"|"--grep=' src/Darkraise/Git/Log/GitLog.cs
grep -n 'public sealed record LogQuery(IReadOnlyList<string> Revisions, int? MaxCount = null)' src/Darkraise/Git/Log/CommitInfo.cs
grep -n 'arguments.AddRange(query.Revisions);' src/Darkraise/Git/Log/GitLog.cs
```

Expected: `0`, `0`, then one line from each of the last two commands. If the first prints `5` and the second `0`, plan F2 already declared the properties: skip Step 6 and do Step 7. Any other result (a partial set, an existing mapping, or a missing anchor line) means plans F2 and F3 disagree about `LogQuery`: stop and report what you found.

- [ ] **Step 4: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitLogFilterTests.cs`:

```csharp
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class GitLogFilterTests : IDisposable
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

    private static string[] Subjects(IEnumerable<CommitInfo> commits) => commits.Select(commit => commit.Subject).ToArray();

    // main: one - two - three - merge - five; feature: two - Four; five renames a.txt to renamed.txt.
    private async Task<string> BuildHistoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "one: add a");
        await _environment.CommitFileAsync(repository, "b.txt", "b\n", "two: add b");
        await _environment.GitAsync(repository, "branch", "feature");
        await _environment.CommitFileAsync(repository, "a.txt", "a\na2\n", "three: edit a");
        await _environment.GitAsync(repository, "checkout", "-q", "feature");
        await _environment.CommitFileAsync(
            repository,
            "c.txt",
            "c\n",
            "Four feature c",
            "--author=Ada Lovelace <ada@example.com>"
        );
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge feature", "feature");
        await _environment.GitAsync(repository, "mv", "a.txt", "renamed.txt");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "five: rename a");
        return repository;
    }

    [Fact]
    public async Task Paths_limit_the_log_to_commits_touching_them()
    {
        var layout = await LayoutAsync(await BuildHistoryAsync());

        var commits = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { Paths = ["renamed.txt"] });

        Assert.Equal(new[] { "five: rename a" }, Subjects(commits));
    }

    [Fact]
    public async Task Follow_tracks_a_file_across_its_rename_and_keeps_real_parents()
    {
        var repository = await BuildHistoryAsync();
        var layout = await LayoutAsync(repository);

        var commits = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { Paths = ["renamed.txt"], Follow = true });

        Assert.Equal(new[] { "five: rename a", "three: edit a", "one: add a" }, Subjects(commits));
        var mergeSha = await _environment.GitAsync(repository, "rev-parse", "HEAD~1");
        Assert.Equal(new[] { mergeSha }, commits[0].Parents);
    }

    [Fact]
    public async Task Follow_with_other_than_one_path_is_rejected()
    {
        var layout = await LayoutAsync(await BuildHistoryAsync());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            ReadAllAsync(layout, new LogQuery(["HEAD"]) { Paths = ["a.txt", "b.txt"], Follow = true })
        );
        await Assert.ThrowsAsync<ArgumentException>(() => ReadAllAsync(layout, new LogQuery(["HEAD"]) { Follow = true }));
    }

    [Fact]
    public async Task Paths_are_literal_not_glob_patterns()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a1.txt", "plain", "plain name");
        await _environment.CommitFileAsync(repository, "a[1].txt", "brackets", "bracket name");
        await _environment.CommitFileAsync(repository, "tài liệu/ghi chú.md", "vi", "unicode name");
        var layout = await LayoutAsync(repository);

        var brackets = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { Paths = ["a[1].txt"] });
        var unicode = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { Paths = ["tài liệu/ghi chú.md"] });

        Assert.Equal(new[] { "bracket name" }, Subjects(brackets));
        Assert.Equal(new[] { "unicode name" }, Subjects(unicode));
    }

    [Fact]
    public async Task The_message_pattern_ignores_case()
    {
        var layout = await LayoutAsync(await BuildHistoryAsync());

        var commits = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { MessagePattern = "FEATURE" });

        Assert.Equal(new[] { "merge feature", "Four feature c" }, Subjects(commits));
    }

    [Fact]
    public async Task The_author_pattern_ignores_case_and_both_patterns_must_match()
    {
        var layout = await LayoutAsync(await BuildHistoryAsync());

        var byAuthor = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { AuthorPattern = "lovelace" });
        var both = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { AuthorPattern = "darkraise", MessagePattern = "feature" });
        var none = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { AuthorPattern = "nobody", MessagePattern = "feature" });

        Assert.Equal(new[] { "Four feature c" }, Subjects(byAuthor));
        Assert.Equal(new[] { "merge feature" }, Subjects(both));
        Assert.Empty(none);
    }

    [Fact]
    public async Task First_parent_skips_merged_branches()
    {
        var layout = await LayoutAsync(await BuildHistoryAsync());

        var commits = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { FirstParent = true });

        Assert.Equal(new[] { "five: rename a", "merge feature", "three: edit a", "two: add b", "one: add a" }, Subjects(commits));
        Assert.Equal(2, commits[1].Parents.Count);
    }

    [Fact]
    public async Task Repository_config_does_not_change_what_the_filters_mean()
    {
        var repository = await BuildHistoryAsync();
        await _environment.GitAsync(repository, "config", "log.follow", "true");
        await _environment.GitAsync(repository, "config", "grep.patternType", "fixed");
        var layout = await LayoutAsync(repository);

        var unfollowed = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { Paths = ["renamed.txt"] });
        var regex = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { MessagePattern = "f.ature" });

        Assert.Equal(new[] { "five: rename a" }, Subjects(unfollowed));
        Assert.Equal(new[] { "merge feature", "Four feature c" }, Subjects(regex));
    }

    [Fact]
    public void Filters_default_to_off()
    {
        var query = new LogQuery(["HEAD"]);

        Assert.Empty(query.Paths);
        Assert.False(query.Follow);
        Assert.Null(query.MessagePattern);
        Assert.Null(query.AuthorPattern);
        Assert.False(query.FirstParent);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 5: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitLogFilterTests`
Expected: build fails with CS0117 (`LogQuery` does not contain a definition for `Paths`). If Step 3 found the properties already declared, the build succeeds and the filter tests fail instead (git ignores the unmapped properties).

- [ ] **Step 6: Add the properties to `LogQuery`**

In `src/Darkraise/Git/Log/CommitInfo.cs`, insert these lines directly after the `{` that follows `public sealed record LogQuery(IReadOnlyList<string> Revisions, int? MaxCount = null)`, before `public static LogQuery AllRefs`:

```csharp
    public IReadOnlyList<string> Paths { get; init; } = [];

    public bool Follow { get; init; }

    public string? MessagePattern { get; init; }

    public string? AuthorPattern { get; init; }

    public bool FirstParent { get; init; }

```

- [ ] **Step 7: Map the filters in `GitLog`**

In `src/Darkraise/Git/Log/GitLog.cs`, make three edits inside `public static class GitLog`.

Directly after the line `        ArgumentNullException.ThrowIfNull(query);` in `ReadAsync`, insert:

```csharp
        if (query.Follow && query.Paths.Count != 1)
            throw new ArgumentException("Follow needs exactly one path.", nameof(query));
```

Replace these two lines:

```csharp
        arguments.AddRange(query.Revisions);
        arguments.Add("--");
```

with:

```csharp
        AddFilters(arguments, query);
        arguments.AddRange(query.Revisions);
        arguments.Add("--");
        foreach (var path in query.Paths)
            arguments.Add(":(literal)" + path);
```

Add this method to the `GitLog` class, directly after the closing brace of `ReadAsync`:

```csharp
    // Patterns are git basic regular expressions, matched case-insensitively; both together must match.
    // --no-follow and --basic-regexp keep log.follow and grep.patternType in the user's config from changing that.
    private static void AddFilters(List<string> arguments, LogQuery query)
    {
        if (query.FirstParent)
            arguments.Add("--first-parent");
        arguments.Add(query.Follow ? "--follow" : "--no-follow");
        if (!string.IsNullOrEmpty(query.MessagePattern))
            arguments.Add("--grep=" + query.MessagePattern);
        if (!string.IsNullOrEmpty(query.AuthorPattern))
            arguments.Add("--author=" + query.AuthorPattern);
        if (!string.IsNullOrEmpty(query.MessagePattern) || !string.IsNullOrEmpty(query.AuthorPattern))
        {
            arguments.Add("--basic-regexp");
            arguments.Add("-i");
        }
    }
```

For checking only: after the three edits, F0's version of the file reads as below. Do not paste it over the file, because plan F2 may have changed other parts of it.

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
        if (query.Follow && query.Paths.Count != 1)
            throw new ArgumentException("Follow needs exactly one path.", nameof(query));

        if (query.Revisions.Count == 0)
            yield break;

        var arguments = new List<string> { "log", "--topo-order", "--no-show-signature", "-z", "--format=" + Format };
        if (query.MaxCount is { } maxCount)
            arguments.Add("--max-count=" + maxCount.ToString(CultureInfo.InvariantCulture));
        AddFilters(arguments, query);
        arguments.AddRange(query.Revisions);
        arguments.Add("--");
        foreach (var path in query.Paths)
            arguments.Add(":(literal)" + path);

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

    // Patterns are git basic regular expressions, matched case-insensitively; both together must match.
    // --no-follow and --basic-regexp keep log.follow and grep.patternType in the user's config from changing that.
    private static void AddFilters(List<string> arguments, LogQuery query)
    {
        if (query.FirstParent)
            arguments.Add("--first-parent");
        arguments.Add(query.Follow ? "--follow" : "--no-follow");
        if (!string.IsNullOrEmpty(query.MessagePattern))
            arguments.Add("--grep=" + query.MessagePattern);
        if (!string.IsNullOrEmpty(query.AuthorPattern))
            arguments.Add("--author=" + query.AuthorPattern);
        if (!string.IsNullOrEmpty(query.MessagePattern) || !string.IsNullOrEmpty(query.AuthorPattern))
        {
            arguments.Add("--basic-regexp");
            arguments.Add("-i");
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

- [ ] **Step 8: Run the tests to verify they pass**

Run: `tools/test.sh Darkraise.Tests.Git.GitLog`
Expected: 0 failed; `GitLogFilterTests` contributes 9 passed, and F0's `GitLogTests` still pass (the filter matches both classes).

- [ ] **Step 9: Commit**

```bash
csharpier format src/Darkraise/Git/Log/CommitInfo.cs src/Darkraise/Git/Log/GitLog.cs tests/Darkraise.Tests/Git/GitLogFilterTests.cs
git add src/Darkraise/Git/Log/CommitInfo.cs src/Darkraise/Git/Log/GitLog.cs tests/Darkraise.Tests/Git/GitLogFilterTests.cs
git commit -m "feat(git): filter the log by path, text and parent"
```

---

### Task 2: Text decoding

**Files:**
- Create: `src/Darkraise/Git/Diff/TextDecoding.cs`
- Test: `tests/Darkraise.Tests/Git/TextDecodingTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `TextDecoding` (Contracts, Task 2)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

The fallback code page is a parameter of the internal overload so the tests do not depend on the machine's culture. `CodePagesEncodingProvider` ships in the shared framework and is AOT-safe.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/TextDecodingTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Diff;

namespace Darkraise.Tests.Git;

public sealed class TextDecodingTests
{
    [Theory]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF, 0x68, 0x69 }, "hi")]
    [InlineData(new byte[] { 0xFF, 0xFE, 0x68, 0x00, 0x69, 0x00 }, "hi")]
    [InlineData(new byte[] { 0xFE, 0xFF, 0x00, 0x68, 0x00, 0x69 }, "hi")]
    [InlineData(new byte[] { 0xFF, 0xFE, 0x00, 0x00, 0x68, 0x00, 0x00, 0x00 }, "h")]
    [InlineData(new byte[] { 0x00, 0x00, 0xFE, 0xFF, 0x00, 0x00, 0x00, 0x68 }, "h")]
    public void A_byte_order_mark_selects_the_encoding_and_is_dropped(byte[] bytes, string expected)
    {
        Assert.Equal(expected, TextDecoding.Decode(bytes));
    }

    [Fact]
    public void Valid_utf8_is_decoded_as_utf8_whatever_the_fallback()
    {
        var bytes = Encoding.UTF8.GetBytes("tiếng Việt ✓\r\n");

        Assert.Equal("tiếng Việt ✓\r\n", TextDecoding.Decode(bytes, null, fallbackCodePage: 1251));
    }

    [Fact]
    public void Invalid_utf8_falls_back_to_the_code_page()
    {
        byte[] bytes = [0x80, 0x20, 0x41];

        Assert.Equal("€ A", TextDecoding.Decode(bytes, null, fallbackCodePage: 1252));
        Assert.Equal("Ђ A", TextDecoding.Decode(bytes, null, fallbackCodePage: 1251));
    }

    [Fact]
    public void The_working_tree_encoding_attribute_is_honoured()
    {
        Assert.Equal("hi", TextDecoding.Decode([0x68, 0x00, 0x69, 0x00], "UTF-16LE"));
        Assert.Equal("hi", TextDecoding.Decode([0x00, 0x68, 0x00, 0x69], "UTF-16BE"));
        Assert.Equal("あ", TextDecoding.Decode([0x82, 0xA0], "SHIFT-JIS"));
        Assert.Equal("é", TextDecoding.Decode([0xE9], "ISO-8859-1"));
    }

    [Fact]
    public void A_byte_order_mark_wins_over_the_attribute_and_an_unknown_attribute_is_ignored()
    {
        Assert.Equal("hi", TextDecoding.Decode([0xFF, 0xFE, 0x68, 0x00, 0x69, 0x00], "SHIFT-JIS"));
        Assert.Equal("hi", TextDecoding.Decode([0xFF, 0xFE, 0x68, 0x00, 0x69, 0x00], "UTF-16LE-BOM"));
        Assert.Equal("ok", TextDecoding.Decode("ok"u8, "no-such-encoding"));
    }

    [Fact]
    public void Empty_input_decodes_to_an_empty_string()
    {
        Assert.Equal("", TextDecoding.Decode([]));
        Assert.False(TextDecoding.LooksBinary([]));
    }

    [Fact]
    public void A_nul_byte_in_the_first_8000_bytes_means_binary()
    {
        var early = new byte[9000];
        Array.Fill(early, (byte)'a');
        early[7999] = 0;
        var late = new byte[9000];
        Array.Fill(late, (byte)'a');
        late[8000] = 0;

        Assert.True(TextDecoding.LooksBinary(early));
        Assert.False(TextDecoding.LooksBinary(late));
        Assert.False(TextDecoding.LooksBinary("plain text\n"u8));
    }

    [Fact]
    public void Utf16_text_with_a_byte_order_mark_is_not_binary()
    {
        Assert.False(TextDecoding.LooksBinary([0xFF, 0xFE, 0x68, 0x00, 0x69, 0x00]));
        Assert.True(TextDecoding.LooksBinary([0xEF, 0xBB, 0xBF, 0x68, 0x00]));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.TextDecodingTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Diff` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Diff/TextDecoding.cs`:

```csharp
using System.Globalization;
using System.Text;
using System.Text.Unicode;

namespace Darkraise.Git.Diff;

public static class TextDecoding
{
    // git's own heuristic (buffer_is_binary): a NUL byte in the first 8000 bytes.
    internal const int BinarySniffLength = 8000;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly UTF32Encoding Utf32BigEndian = new(bigEndian: true, byteOrderMark: true);

    static TextDecoding() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    // The ANSI code page of the current culture, used for text that is not valid UTF-8.
    internal static int DefaultFallbackCodePage
    {
        get
        {
            var codePage = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
            return codePage is <= 0 or 65001 ? 1252 : codePage;
        }
    }

    public static string Decode(ReadOnlySpan<byte> bytes, string? workingTreeEncoding = null) =>
        Decode(bytes, workingTreeEncoding, DefaultFallbackCodePage);

    internal static string Decode(ReadOnlySpan<byte> bytes, string? workingTreeEncoding, int fallbackCodePage)
    {
        if (TryDetectBom(bytes, out var bomEncoding, out var bomLength))
            return bomEncoding.GetString(bytes[bomLength..]);
        if (TryGetEncoding(workingTreeEncoding, out var declared))
            return declared.GetString(bytes);
        return Utf8.IsValid(bytes) ? Utf8NoBom.GetString(bytes) : Fallback(fallbackCodePage).GetString(bytes);
    }

    public static bool LooksBinary(ReadOnlySpan<byte> bytes)
    {
        // UTF-16 and UTF-32 text is full of NUL bytes; a byte-order mark says it is text all the same.
        if (TryDetectBom(bytes, out var encoding, out _) && encoding is not UTF8Encoding)
            return false;
        return bytes[..Math.Min(bytes.Length, BinarySniffLength)].IndexOf((byte)0) >= 0;
    }

    internal static Encoding Fallback(int codePage)
    {
        try
        {
            return Encoding.GetEncoding(codePage);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return Encoding.Latin1;
        }
    }

    internal static bool TryDetectBom(ReadOnlySpan<byte> bytes, out Encoding encoding, out int length)
    {
        // UTF-32 LE must be tested before UTF-16 LE: FF FE 00 00 starts with the UTF-16 LE mark.
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE, 0x00, 0x00]))
            (encoding, length) = (Encoding.UTF32, 4);
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0x00, 0x00, 0xFE, 0xFF]))
            (encoding, length) = (Utf32BigEndian, 4);
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
            (encoding, length) = (Utf8NoBom, 3);
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
            (encoding, length) = (Encoding.Unicode, 2);
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
            (encoding, length) = (Encoding.BigEndianUnicode, 2);
        else
        {
            (encoding, length) = (Utf8NoBom, 0);
            return false;
        }
        return true;
    }

    // working-tree-encoding takes iconv names such as UTF-16LE-BOM or SHIFT-JIS.
    private static bool TryGetEncoding(string? name, out Encoding encoding)
    {
        encoding = Utf8NoBom;
        if (string.IsNullOrWhiteSpace(name))
            return false;

        var trimmed = name.Trim();
        if (trimmed.EndsWith("-BOM", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];
        foreach (var candidate in new[] { trimmed, trimmed.Replace('-', '_') })
        {
            try
            {
                encoding = Encoding.GetEncoding(candidate);
                return true;
            }
            catch (ArgumentException)
            {
                // Try the next spelling.
            }
        }
        return false;
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.TextDecodingTests`
Expected: PASS, 12 tests (5 theory rows, 7 facts).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Diff/TextDecoding.cs tests/Darkraise.Tests/Git/TextDecodingTests.cs
git add src/Darkraise/Git/Diff/TextDecoding.cs tests/Darkraise.Tests/Git/TextDecodingTests.cs
git commit -m "feat(git): decode text with BOM and code pages"
```

---

### Task 3: Diff model and quoted paths

**Files:**
- Create: `src/Darkraise/Git/Diff/FileDiff.cs`
- Create: `src/Darkraise/Git/Diff/GitQuotedPath.cs`
- Test: `tests/Darkraise.Tests/Git/GitQuotedPathTests.cs`

**Interfaces:**
- Consumes: F0's `ChangeKind` (Contracts, "Consumed from plan F0")
- Produces: `DiffLineKind`, `DiffLine`, `DiffHunk`, `FileDiff`, `DiffOptions`, `GitQuotedPath` (Contracts, Task 3)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

The records are exactly program contract F3; `GitQuotedPath` reads the C-quoted names git prints for paths that hold `"`, a backslash or a control character, which `core.quotepath=off` does not prevent.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitQuotedPathTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Diff;

namespace Darkraise.Tests.Git;

public sealed class GitQuotedPathTests
{
    [Theory]
    [InlineData("\"a\\tb\"", "a\tb", 6)]
    [InlineData("\"quo\\\"te\" rest", "quo\"te", 9)]
    [InlineData("\"back\\\\slash\"", "back\\slash", 13)]
    [InlineData("\"t\\303\\240i\"", "tài", 12)]
    public void Quoted_paths_are_c_unquoted(string quoted, string expected, int consumed)
    {
        Assert.True(GitQuotedPath.TryUnquote(Encoding.UTF8.GetBytes(quoted), out var value, out var used));
        Assert.Equal(expected, value);
        Assert.Equal(consumed, used);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("\"unterminated")]
    [InlineData("\"bad \\q escape\"")]
    [InlineData("\"short \\30\"")]
    public void Malformed_quoted_paths_are_rejected(string quoted)
    {
        Assert.False(GitQuotedPath.TryUnquote(Encoding.UTF8.GetBytes(quoted), out _, out _));
    }

    [Fact]
    public void Read_unquotes_a_quoted_path_and_passes_a_plain_one_through()
    {
        Assert.Equal("a\tb", GitQuotedPath.Read("\"a\\tb\""u8));
        Assert.Equal("tài liệu/ghi chú.md", GitQuotedPath.Read(Encoding.UTF8.GetBytes("tài liệu/ghi chú.md")));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitQuotedPathTests`
Expected: build fails with CS0103 (`GitQuotedPath` does not exist in the current context).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Diff/FileDiff.cs`:

```csharp
using Darkraise.Git.Log;

namespace Darkraise.Git.Diff;

public enum DiffLineKind
{
    Context,
    Added,
    Deleted,
    NoNewlineMarker,
}

public sealed record DiffLine(DiffLineKind Kind, int? OldLine, int? NewLine, string Text);

public sealed record DiffHunk(
    int OldStart,
    int OldCount,
    int NewStart,
    int NewCount,
    string Header,
    IReadOnlyList<DiffLine> Lines
);

public sealed record FileDiff(
    string? OldPath,
    string? NewPath,
    ChangeKind Kind,
    bool IsBinary,
    string? OldMode,
    string? NewMode,
    int? Similarity,
    IReadOnlyList<DiffHunk> Hunks,
    bool IsTruncated
);

public sealed record DiffOptions
{
    public int ContextLines { get; init; } = 3;

    public bool IgnoreWhitespace { get; init; }

    public int MaxLines { get; init; } = 5000;

    public int MaxBytes { get; init; } = 1_048_576;
}
```

Create `src/Darkraise/Git/Diff/GitQuotedPath.cs`:

```csharp
using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Git.Diff;

// git quotes a path that holds a control character, '"' or '\' as a C string, even with core.quotepath=off.
internal static class GitQuotedPath
{
    // Reads a quoted string that starts at input[0]; consumed counts the bytes through the closing quote.
    internal static bool TryUnquote(ReadOnlySpan<byte> input, out string value, out int consumed)
    {
        value = "";
        consumed = 0;
        if (input.IsEmpty || input[0] != (byte)'"')
            return false;

        var bytes = new List<byte>(input.Length);
        for (var i = 1; i < input.Length; i++)
        {
            var current = input[i];
            if (current == (byte)'"')
            {
                value = Encoding.UTF8.GetString(CollectionsMarshal.AsSpan(bytes));
                consumed = i + 1;
                return true;
            }
            if (current != (byte)'\\')
            {
                bytes.Add(current);
                continue;
            }

            if (++i >= input.Length)
                return false;
            var escaped = input[i];
            switch (escaped)
            {
                case (byte)'a':
                    bytes.Add(0x07);
                    break;
                case (byte)'b':
                    bytes.Add(0x08);
                    break;
                case (byte)'t':
                    bytes.Add(0x09);
                    break;
                case (byte)'n':
                    bytes.Add(0x0A);
                    break;
                case (byte)'v':
                    bytes.Add(0x0B);
                    break;
                case (byte)'f':
                    bytes.Add(0x0C);
                    break;
                case (byte)'r':
                    bytes.Add(0x0D);
                    break;
                case (byte)'"':
                case (byte)'\\':
                    bytes.Add(escaped);
                    break;
                case >= (byte)'0' and <= (byte)'3':
                    if (i + 2 >= input.Length || !IsOctal(input[i + 1]) || !IsOctal(input[i + 2]))
                        return false;
                    bytes.Add((byte)(((escaped - '0') << 6) | ((input[i + 1] - '0') << 3) | (input[i + 2] - '0')));
                    i += 2;
                    break;
                default:
                    return false;
            }
        }

        return false;
    }

    // A path that is either quoted or runs to the end of the text.
    internal static string Read(ReadOnlySpan<byte> text) =>
        text.Length > 0 && text[0] == (byte)'"' && TryUnquote(text, out var value, out _) ? value : Encoding.UTF8.GetString(text);

    private static bool IsOctal(byte value) => value is >= (byte)'0' and <= (byte)'7';
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitQuotedPathTests`
Expected: PASS, 9 tests (8 theory rows, 1 fact).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Diff/FileDiff.cs src/Darkraise/Git/Diff/GitQuotedPath.cs tests/Darkraise.Tests/Git/GitQuotedPathTests.cs
git add src/Darkraise/Git/Diff/FileDiff.cs src/Darkraise/Git/Diff/GitQuotedPath.cs tests/Darkraise.Tests/Git/GitQuotedPathTests.cs
git commit -m "feat(git): add the diff model and path unquoting"
```

---

### Task 4: Unified diff parser

**Files:**
- Create: `src/Darkraise/Git/Diff/UnifiedDiffParser.cs`
- Test: `tests/Darkraise.Tests/Git/UnifiedDiffParserTests.cs`

**Interfaces:**
- Consumes: `TextDecoding` (Task 2); `FileDiff` and friends, `GitQuotedPath` (Task 3); F0's `ChangeKind`
- Produces: `UnifiedDiffParser` and its semantics (Contracts, Task 4)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

The test inputs are git output recorded on 2026-10-05 (see Assumptions), including the tab git appends after a `---` name with a space, quoted names, a type change printed as a deletion plus an addition, and a `-` body line that looks like a `---` header.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/UnifiedDiffParserTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class UnifiedDiffParserTests
{
    private static readonly DiffOptions Defaults = new();

    private static IReadOnlyList<FileDiff> Parse(string output, DiffOptions? options = null) =>
        UnifiedDiffParser.Parse(Encoding.UTF8.GetBytes(output), options ?? Defaults, 1252);

    private static DiffLine Context(int oldLine, int newLine, string text) => new(DiffLineKind.Context, oldLine, newLine, text);

    private static DiffLine Added(int newLine, string text) => new(DiffLineKind.Added, null, newLine, text);

    private static DiffLine Deleted(int oldLine, string text) => new(DiffLineKind.Deleted, oldLine, null, text);

    private static DiffLine NoNewline() => new(DiffLineKind.NoNewlineMarker, null, null, "No newline at end of file");

    [Fact]
    public void A_renamed_file_keeps_its_hunk_line_numbers_and_header()
    {
        var files = Parse(
            "diff --git a/big.txt b/moved-big.txt\n"
                + "similarity index 90%\n"
                + "rename from big.txt\n"
                + "rename to moved-big.txt\n"
                + "index e8823e1..5401050 100644\n"
                + "--- a/big.txt\n"
                + "+++ b/moved-big.txt\n"
                + "@@ -12,7 +12,7 @@ section\n"
                + " 12\n 13\n 14\n-15\n+fifteen\n 16\n 17\n 18\n"
        );

        var file = Assert.Single(files);
        Assert.Equal(("big.txt", "moved-big.txt"), (file.OldPath, file.NewPath));
        Assert.Equal(ChangeKind.Renamed, file.Kind);
        Assert.Equal(90, file.Similarity);
        Assert.Equal(("100644", "100644"), (file.OldMode, file.NewMode));
        Assert.False(file.IsBinary);
        Assert.False(file.IsTruncated);
        var hunk = Assert.Single(file.Hunks);
        Assert.Equal((12, 7, 12, 7), (hunk.OldStart, hunk.OldCount, hunk.NewStart, hunk.NewCount));
        Assert.Equal("@@ -12,7 +12,7 @@ section", hunk.Header);
        Assert.Equal(
            new[]
            {
                Context(12, 12, "12"),
                Context(13, 13, "13"),
                Context(14, 14, "14"),
                Deleted(15, "15"),
                Added(15, "fifteen"),
                Context(16, 16, "16"),
                Context(17, 17, "17"),
                Context(18, 18, "18"),
            },
            hunk.Lines
        );
    }

    [Fact]
    public void Spaces_carriage_returns_and_missing_final_newlines_survive()
    {
        var files = Parse(
            "diff --git a/file with space.txt b/file with space.txt\n"
                + "index 83db48f..a16f0f7 100644\n"
                + "--- a/file with space.txt\t\n"
                + "+++ b/file with space.txt\t\n"
                + "@@ -1,3 +1,4 @@\n"
                + " line1\n-line2\n+line2 changed\n line3\n+line4\n"
                + "diff --git a/crlf.txt b/crlf.txt\n"
                + "index 0aa0f34..a092d71 100644\n"
                + "--- a/crlf.txt\n"
                + "+++ b/crlf.txt\n"
                + "@@ -1,2 +1,2 @@\n"
                + " x\r\n-y\r\n+Y\r\n"
                + "diff --git a/nonl.txt b/nonl.txt\n"
                + "index 20cbb4d..0ba6e66 100644\n"
                + "--- a/nonl.txt\n"
                + "+++ b/nonl.txt\n"
                + "@@ -1 +1 @@\n"
                + "-no newline\n\\ No newline at end of file\n+no newline changed\n\\ No newline at end of file\n"
        );

        Assert.Equal(3, files.Count);
        Assert.Equal(("file with space.txt", "file with space.txt"), (files[0].OldPath, files[0].NewPath));
        Assert.Equal(
            new[]
            {
                Context(1, 1, "line1"),
                Deleted(2, "line2"),
                Added(2, "line2 changed"),
                Context(3, 3, "line3"),
                Added(4, "line4"),
            },
            files[0].Hunks[0].Lines
        );
        Assert.Equal(new[] { Context(1, 1, "x\r"), Deleted(2, "y\r"), Added(2, "Y\r") }, files[1].Hunks[0].Lines);
        var noNewline = Assert.Single(files[2].Hunks);
        Assert.Equal((1, 1, 1, 1), (noNewline.OldStart, noNewline.OldCount, noNewline.NewStart, noNewline.NewCount));
        Assert.Equal(
            new[] { Deleted(1, "no newline"), NoNewline(), Added(1, "no newline changed"), NoNewline() },
            noNewline.Lines
        );
    }

    [Fact]
    public void Sections_without_hunks_take_their_names_from_the_headers()
    {
        var files = Parse(
            "diff --git a/mode.sh b/mode.sh\n"
                + "old mode 100644\n"
                + "new mode 100755\n"
                + "diff --git a/bin.dat b/bin.dat\n"
                + "index 88768ef..3e3315e 100644\n"
                + "Binary files a/bin.dat and b/bin.dat differ\n"
                + "diff --git a/empty.txt b/empty.txt\n"
                + "new file mode 100644\n"
                + "index 0000000..e69de29\n"
                + "diff --git \"a/old\\tname.txt\" \"b/new\\tname.txt\"\n"
                + "similarity index 100%\n"
                + "rename from \"old\\tname.txt\"\n"
                + "rename to \"new\\tname.txt\"\n"
                + "diff --git a/c1.txt b/c2.txt\n"
                + "similarity index 100%\n"
                + "copy from c1.txt\n"
                + "copy to c2.txt\n"
                + "diff --git a/newbin.dat b/newbin.dat\n"
                + "new file mode 100644\n"
                + "index 0000000..8f90c8a\n"
                + "Binary files /dev/null and b/newbin.dat differ\n"
        );

        Assert.Equal(6, files.Count);
        Assert.All(files, file => Assert.Empty(file.Hunks));
        Assert.Equal(
            new FileDiff("mode.sh", "mode.sh", ChangeKind.Modified, false, "100644", "100755", null, files[0].Hunks, false),
            files[0]
        );
        Assert.Equal(
            new FileDiff("bin.dat", "bin.dat", ChangeKind.Modified, true, "100644", "100644", null, files[1].Hunks, false),
            files[1]
        );
        Assert.Equal(
            new FileDiff(null, "empty.txt", ChangeKind.Added, false, null, "100644", null, files[2].Hunks, false),
            files[2]
        );
        Assert.Equal(
            new FileDiff("old\tname.txt", "new\tname.txt", ChangeKind.Renamed, false, null, null, 100, files[3].Hunks, false),
            files[3]
        );
        Assert.Equal(
            new FileDiff("c1.txt", "c2.txt", ChangeKind.Copied, false, null, null, 100, files[4].Hunks, false),
            files[4]
        );
        Assert.Equal(
            new FileDiff(null, "newbin.dat", ChangeKind.Added, true, null, "100644", null, files[5].Hunks, false),
            files[5]
        );
    }

    [Fact]
    public void Quoted_and_octal_escaped_names_are_unquoted()
    {
        var files = Parse(
            "diff --git \"a/quo\\\"te.txt\" \"b/quo\\\"te.txt\"\n"
                + "index bca70f3..d169a2f 100644\n"
                + "--- \"a/quo\\\"te.txt\"\n"
                + "+++ \"b/quo\\\"te.txt\"\n"
                + "@@ -1 +1 @@\n"
                + "-q\n+q2\n"
                + "diff --git \"a/t\\303\\240i.md\" \"b/t\\303\\240i.md\"\n"
                + "old mode 100644\n"
                + "new mode 100755\n"
        );

        Assert.Equal(("quo\"te.txt", "quo\"te.txt"), (files[0].OldPath, files[0].NewPath));
        Assert.Equal(("tài.md", "tài.md"), (files[1].OldPath, files[1].NewPath));
    }

    [Fact]
    public void Body_lines_that_look_like_headers_stay_in_their_hunk()
    {
        var files = Parse(
            "diff --git a/notes.md b/notes.md\n"
                + "index 1111111..2222222 100644\n"
                + "--- a/notes.md\n"
                + "+++ b/notes.md\n"
                + "@@ -1,3 +1 @@\n"
                + " keep\n--- a/fake\n-++ b/fake\n"
                + "diff --git a/next.txt b/next.txt\n"
                + "index 3333333..4444444 100644\n"
                + "--- a/next.txt\n"
                + "+++ b/next.txt\n"
                + "@@ -1 +1 @@\n"
                + "-old\n+new\n"
        );

        Assert.Equal(2, files.Count);
        Assert.Equal(new[] { Context(1, 1, "keep"), Deleted(2, "-- a/fake"), Deleted(3, "++ b/fake") }, files[0].Hunks[0].Lines);
        Assert.Equal("next.txt", files[1].NewPath);
    }

    [Fact]
    public void A_deletion_followed_by_an_addition_of_the_same_path_is_a_type_change()
    {
        var files = Parse(
            "diff --git a/f.txt b/f.txt\n"
                + "deleted file mode 100644\n"
                + "index ce01362..0000000\n"
                + "--- a/f.txt\n"
                + "+++ /dev/null\n"
                + "@@ -1 +0,0 @@\n"
                + "-hello\n"
                + "diff --git a/f.txt b/f.txt\n"
                + "new file mode 120000\n"
                + "index 0000000..1de5659\n"
                + "--- /dev/null\n"
                + "+++ b/f.txt\n"
                + "@@ -0,0 +1 @@\n"
                + "+target\n"
                + "\\ No newline at end of file\n"
        );

        var file = Assert.Single(files);
        Assert.Equal(ChangeKind.TypeChanged, file.Kind);
        Assert.Equal(("f.txt", "f.txt"), (file.OldPath, file.NewPath));
        Assert.Equal(("100644", "120000"), (file.OldMode, file.NewMode));
        Assert.Equal(2, file.Hunks.Count);
        Assert.Equal(new[] { Deleted(1, "hello") }, file.Hunks[0].Lines);
        Assert.Equal(new[] { Added(1, "target"), NoNewline() }, file.Hunks[1].Lines);
    }

    private static string TypeChange(int deleted, int added)
    {
        var text = new StringBuilder();
        text.Append("diff --git a/f.txt b/f.txt\ndeleted file mode 100644\nindex ce01362..0000000\n");
        text.Append($"--- a/f.txt\n+++ /dev/null\n@@ -1,{deleted} +0,0 @@\n");
        for (var i = 1; i <= deleted; i++)
            text.Append($"-old {i}\n");
        text.Append("diff --git a/f.txt b/f.txt\nnew file mode 120000\nindex 0000000..1de5659\n");
        text.Append($"--- /dev/null\n+++ b/f.txt\n@@ -0,0 +1,{added} @@\n");
        for (var i = 1; i <= added; i++)
            text.Append($"+new {i}\n");
        return text.ToString();
    }

    [Fact]
    public void A_type_change_is_truncated_as_a_whole()
    {
        var bothUnder = Assert.Single(Parse(TypeChange(6, 6), new DiffOptions { MaxLines = 10 }));
        var oneOver = Assert.Single(Parse(TypeChange(12, 2), new DiffOptions { MaxLines = 10 }));
        var fits = Assert.Single(Parse(TypeChange(5, 5), new DiffOptions { MaxLines = 10 }));

        Assert.Equal((ChangeKind.TypeChanged, true), (bothUnder.Kind, bothUnder.IsTruncated));
        Assert.Empty(bothUnder.Hunks);
        Assert.True(oneOver.IsTruncated);
        Assert.Empty(oneOver.Hunks);
        Assert.False(fits.IsTruncated);
        Assert.Equal(2, fits.Hunks.Count);
    }

    [Fact]
    public void A_submodule_gitlink_is_an_ordinary_one_line_section()
    {
        var files = Parse(
            "diff --git a/mod b/mod\n"
                + "new file mode 160000\n"
                + "index 0000000..bfe8f76\n"
                + "--- /dev/null\n"
                + "+++ b/mod\n"
                + "@@ -0,0 +1 @@\n"
                + "+Subproject commit bfe8f7668c44b45cf74ef846d6a1b3bcac442edf\n"
        );

        var file = Assert.Single(files);
        Assert.Equal((null, "mod", ChangeKind.Added, "160000"), (file.OldPath, file.NewPath, file.Kind, file.NewMode));
        Assert.Equal(new[] { Added(1, "Subproject commit bfe8f7668c44b45cf74ef846d6a1b3bcac442edf") }, file.Hunks[0].Lines);
    }

    private static string AddedFile(string name, int lines)
    {
        var text = new StringBuilder();
        text.Append($"diff --git a/{name} b/{name}\nnew file mode 100644\nindex 0000000..1234567\n--- /dev/null\n+++ b/{name}\n");
        text.Append($"@@ -0,0 +1,{lines} @@\n");
        for (var i = 1; i <= lines; i++)
            text.Append($"+line {i}\n");
        return text.ToString();
    }

    [Fact]
    public void A_file_over_the_line_limit_is_truncated_without_hunks()
    {
        var files = Parse(AddedFile("big.txt", 20) + AddedFile("small.txt", 3), new DiffOptions { MaxLines = 10 });

        Assert.True(files[0].IsTruncated);
        Assert.Empty(files[0].Hunks);
        Assert.Equal((ChangeKind.Added, "big.txt"), (files[0].Kind, files[0].NewPath));
        Assert.False(files[1].IsTruncated);
        Assert.Equal(3, files[1].Hunks[0].Lines.Count);
    }

    [Fact]
    public void A_file_over_the_byte_limit_is_truncated_and_a_file_at_the_limit_is_not()
    {
        var exact = AddedFile("exact.txt", 3);
        var limit = Encoding.UTF8.GetByteCount(exact);

        var over = Parse(AddedFile("big.txt", 20), new DiffOptions { MaxBytes = limit });
        var at = Parse(exact, new DiffOptions { MaxBytes = limit });

        Assert.True(Assert.Single(over).IsTruncated);
        Assert.False(Assert.Single(at).IsTruncated);
        Assert.Equal(3, at[0].Hunks[0].Lines.Count);
    }

    [Fact]
    public void Content_that_is_not_utf8_is_decoded_with_the_fallback_code_page_per_file()
    {
        var output = new List<byte>();
        output.AddRange(
            Encoding.UTF8.GetBytes(
                "diff --git a/latin.txt b/latin.txt\nindex 1111111..2222222 100644\n--- a/latin.txt\n+++ b/latin.txt\n@@ -1 +1 @@\n-cafe\n+caf"
            )
        );
        output.Add(0xE9);
        output.AddRange(
            Encoding.UTF8.GetBytes(
                "\ndiff --git a/vi.txt b/vi.txt\nindex 3333333..4444444 100644\n--- a/vi.txt\n+++ b/vi.txt\n@@ -1 +1 @@\n-cu\n+tiếng Việt\n"
            )
        );

        var files = UnifiedDiffParser.Parse(output.ToArray(), Defaults, 1252);

        Assert.Equal(new[] { Deleted(1, "cafe"), Added(1, "café") }, files[0].Hunks[0].Lines);
        Assert.Equal(new[] { Deleted(1, "cu"), Added(1, "tiếng Việt") }, files[1].Hunks[0].Lines);
    }

    [Fact]
    public void A_blank_context_line_without_its_space_is_still_context()
    {
        var files = Parse(
            "diff --git a/a.txt b/a.txt\nindex 1111111..2222222 100644\n--- a/a.txt\n+++ b/a.txt\n@@ -1,3 +1,3 @@\n a\n\n-b\n+B\n"
        );

        Assert.Equal(new[] { Context(1, 1, "a"), Context(2, 2, ""), Deleted(3, "b"), Added(3, "B") }, files[0].Hunks[0].Lines);
    }

    [Fact]
    public void Output_without_sections_yields_nothing_and_leading_text_is_ignored()
    {
        Assert.Empty(Parse(""));
        Assert.Empty(Parse("0123456789abcdef0123456789abcdef01234567\n"));
        Assert.Single(Parse("commit header\ndiff --git a/x b/x\nold mode 100644\nnew mode 100755\n"));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.UnifiedDiffParserTests`
Expected: build fails with CS0103 (`UnifiedDiffParser` does not exist in the current context).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Diff/UnifiedDiffParser.cs`:

```csharp
using System.Globalization;
using System.Text;
using System.Text.Unicode;
using Darkraise.Git.Log;

namespace Darkraise.Git.Diff;

// Parses git's patch output ("diff --git" sections). Paths come from the rename/copy lines, then the ---/+++
// lines, then the "diff --git" header, so mode-only, binary and empty-file sections still get their names.
public static class UnifiedDiffParser
{
    public static IReadOnlyList<FileDiff> Parse(ReadOnlySpan<byte> output, DiffOptions options) =>
        Parse(output, options, TextDecoding.DefaultFallbackCodePage);

    internal static IReadOnlyList<FileDiff> Parse(ReadOnlySpan<byte> output, DiffOptions options, int fallbackCodePage)
    {
        ArgumentNullException.ThrowIfNull(options);

        var files = new List<(FileDiff Diff, int Lines, long Bytes)>();
        FileSection? file = null;
        HunkSection? hunk = null;
        var position = 0;
        while (position < output.Length)
        {
            var start = position;
            var newline = output[start..].IndexOf((byte)'\n');
            var length = newline < 0 ? output.Length - start : newline;
            position = newline < 0 ? output.Length : start + length + 1;
            var line = output.Slice(start, length);

            if (line.StartsWith("diff --git "u8))
            {
                if (file is not null)
                    files.Add((file.Build(output, options, fallbackCodePage), file.LineCount, file.Bytes));
                file = new FileSection(line["diff --git "u8.Length..]);
                hunk = null;
                file.Bytes += position - start;
                continue;
            }
            if (file is null)
                continue;

            file.Bytes += position - start;
            if (hunk is not null && hunk.TryAdd(file, line, start, options))
                continue;
            hunk = null;

            if (line.StartsWith("@@ "u8) && HunkSection.TryParse(line, start, out var parsed))
            {
                hunk = parsed;
                file.Hunks.Add(parsed);
                continue;
            }
            file.ReadHeaderLine(line);
        }

        if (file is not null)
            files.Add((file.Build(output, options, fallbackCodePage), file.LineCount, file.Bytes));
        return MergeTypeChanges(files, options);
    }

    // git shows a type change (file to symlink, file to submodule) as a deletion followed by an addition.
    // The limits apply to the merged entry as a whole.
    private static List<FileDiff> MergeTypeChanges(List<(FileDiff Diff, int Lines, long Bytes)> files, DiffOptions options)
    {
        var merged = new List<FileDiff>(files.Count);
        for (var i = 0; i < files.Count; i++)
        {
            var current = files[i];
            if (
                i + 1 < files.Count
                && current.Diff.Kind == ChangeKind.Deleted
                && files[i + 1] is { Diff.Kind: ChangeKind.Added } next
                && current.Diff.OldPath is not null
                && current.Diff.OldPath == next.Diff.NewPath
            )
            {
                var truncated =
                    current.Diff.IsTruncated
                    || next.Diff.IsTruncated
                    || current.Lines + next.Lines > options.MaxLines
                    || current.Bytes + next.Bytes > options.MaxBytes;
                merged.Add(
                    new FileDiff(
                        current.Diff.OldPath,
                        next.Diff.NewPath,
                        ChangeKind.TypeChanged,
                        current.Diff.IsBinary || next.Diff.IsBinary,
                        current.Diff.OldMode,
                        next.Diff.NewMode,
                        null,
                        truncated ? [] : [.. current.Diff.Hunks, .. next.Diff.Hunks],
                        truncated
                    )
                );
                i++;
                continue;
            }
            merged.Add(current.Diff);
        }
        return merged;
    }

    private readonly record struct RawLine(DiffLineKind Kind, int? OldLine, int? NewLine, int Start, int Length);

    private sealed class HunkSection
    {
        private int _nextOld;
        private int _nextNew;
        private int _remainingOld;
        private int _remainingNew;

        private HunkSection(int oldStart, int oldCount, int newStart, int newCount, int headerStart, int headerLength)
        {
            OldStart = oldStart;
            OldCount = oldCount;
            NewStart = newStart;
            NewCount = newCount;
            HeaderStart = headerStart;
            HeaderLength = headerLength;
            _nextOld = oldStart;
            _nextNew = newStart;
            _remainingOld = oldCount;
            _remainingNew = newCount;
        }

        public int OldStart { get; }

        public int OldCount { get; }

        public int NewStart { get; }

        public int NewCount { get; }

        public int HeaderStart { get; }

        public int HeaderLength { get; }

        public List<RawLine> Lines { get; } = [];

        // "@@ -a[,b] +c[,d] @@[ context]"; an omitted count means 1.
        public static bool TryParse(ReadOnlySpan<byte> line, int start, out HunkSection hunk)
        {
            hunk = null!;
            var rest = line[3..];
            if (rest.IsEmpty || rest[0] != (byte)'-')
                return false;
            rest = rest[1..];
            if (!TryRange(ref rest, out var oldStart, out var oldCount) || !rest.StartsWith(" +"u8))
                return false;
            rest = rest[2..];
            if (!TryRange(ref rest, out var newStart, out var newCount) || !rest.StartsWith(" @@"u8))
                return false;
            hunk = new HunkSection(oldStart, oldCount, newStart, newCount, start, line.Length);
            return true;
        }

        private static bool TryRange(ref ReadOnlySpan<byte> text, out int first, out int count)
        {
            count = 1;
            if (!TryNumber(ref text, out first))
                return false;
            if (text.IsEmpty || text[0] != (byte)',')
                return true;
            text = text[1..];
            return TryNumber(ref text, out count);
        }

        private static bool TryNumber(ref ReadOnlySpan<byte> text, out int value)
        {
            var digits = 0;
            while (digits < text.Length && text[digits] is >= (byte)'0' and <= (byte)'9')
                digits++;
            var parsed = int.TryParse(text[..digits], NumberStyles.None, CultureInfo.InvariantCulture, out value);
            text = text[digits..];
            return digits > 0 && parsed;
        }

        // A body line belongs to the hunk while its counts are not used up; the no-newline marker may follow the last.
        public bool TryAdd(FileSection file, ReadOnlySpan<byte> line, int start, DiffOptions options)
        {
            RawLine raw;
            if (!line.IsEmpty && line[0] == (byte)'\\')
            {
                var textStart = Math.Min(2, line.Length);
                raw = new RawLine(DiffLineKind.NoNewlineMarker, null, null, start + textStart, line.Length - textStart);
            }
            else
            {
                if (_remainingOld <= 0 && _remainingNew <= 0)
                    return false;

                // An empty line is a blank context line whose leading space was stripped.
                var marker = line.IsEmpty ? (byte)' ' : line[0];
                var textStart = line.IsEmpty ? start : start + 1;
                var textLength = Math.Max(0, line.Length - 1);
                switch (marker)
                {
                    case (byte)' ':
                        raw = new RawLine(DiffLineKind.Context, _nextOld++, _nextNew++, textStart, textLength);
                        _remainingOld--;
                        _remainingNew--;
                        break;
                    case (byte)'+':
                        raw = new RawLine(DiffLineKind.Added, null, _nextNew++, textStart, textLength);
                        _remainingNew--;
                        break;
                    case (byte)'-':
                        raw = new RawLine(DiffLineKind.Deleted, _nextOld++, null, textStart, textLength);
                        _remainingOld--;
                        break;
                    default:
                        return false;
                }
            }

            file.LineCount++;
            if (file.LineCount > options.MaxLines || file.Bytes > options.MaxBytes)
                file.IsTruncated = true;
            if (!file.IsTruncated)
                Lines.Add(raw);
            return true;
        }
    }

    private sealed class FileSection(ReadOnlySpan<byte> headerNames)
    {
        private readonly (string? Old, string? New) _headerNames = ParseHeaderNames(headerNames);
        private ChangeKind? _kind;
        private bool _isBinary;
        private string? _oldMode;
        private string? _newMode;
        private string? _indexMode;
        private int? _similarity;
        private string? _renameFrom;
        private string? _renameTo;
        private string? _minusPath;
        private string? _plusPath;

        public List<HunkSection> Hunks { get; } = [];

        public long Bytes { get; set; }

        public int LineCount { get; set; }

        public bool IsTruncated { get; set; }

        public void ReadHeaderLine(ReadOnlySpan<byte> line)
        {
            if (line.StartsWith("old mode "u8))
                _oldMode = Text(line["old mode "u8.Length..]);
            else if (line.StartsWith("new mode "u8))
                _newMode = Text(line["new mode "u8.Length..]);
            else if (line.StartsWith("deleted file mode "u8))
            {
                _kind = ChangeKind.Deleted;
                _oldMode = Text(line["deleted file mode "u8.Length..]);
            }
            else if (line.StartsWith("new file mode "u8))
            {
                _kind = ChangeKind.Added;
                _newMode = Text(line["new file mode "u8.Length..]);
            }
            else if (line.StartsWith("similarity index "u8))
                _similarity = Percent(line["similarity index "u8.Length..]);
            else if (line.StartsWith("rename from "u8))
            {
                _kind = ChangeKind.Renamed;
                _renameFrom = GitQuotedPath.Read(line["rename from "u8.Length..]);
            }
            else if (line.StartsWith("rename to "u8))
                _renameTo = GitQuotedPath.Read(line["rename to "u8.Length..]);
            else if (line.StartsWith("copy from "u8))
            {
                _kind = ChangeKind.Copied;
                _renameFrom = GitQuotedPath.Read(line["copy from "u8.Length..]);
            }
            else if (line.StartsWith("copy to "u8))
                _renameTo = GitQuotedPath.Read(line["copy to "u8.Length..]);
            else if (line.StartsWith("index "u8))
            {
                var space = line["index "u8.Length..].IndexOf((byte)' ');
                if (space >= 0)
                    _indexMode = Text(line[("index "u8.Length + space + 1)..]);
            }
            else if (line.StartsWith("--- "u8))
                _minusPath = PatchPath(line[4..]);
            else if (line.StartsWith("+++ "u8))
                _plusPath = PatchPath(line[4..]);
            else if (line.StartsWith("Binary files "u8) || line.StartsWith("GIT binary patch"u8))
                _isBinary = true;
        }

        public FileDiff Build(ReadOnlySpan<byte> output, DiffOptions options, int fallbackCodePage)
        {
            var kind = _kind ?? ChangeKind.Modified;
            var oldPath = kind == ChangeKind.Added ? null : _renameFrom ?? _minusPath ?? _headerNames.Old;
            var newPath = kind == ChangeKind.Deleted ? null : _renameTo ?? _plusPath ?? _headerNames.New;
            var oldMode = kind == ChangeKind.Added ? null : _oldMode ?? _indexMode;
            var newMode = kind == ChangeKind.Deleted ? null : _newMode ?? _indexMode;
            if (Bytes > options.MaxBytes)
                IsTruncated = true;

            IReadOnlyList<DiffHunk> hunks = IsTruncated ? [] : BuildHunks(output, fallbackCodePage);
            return new FileDiff(oldPath, newPath, kind, _isBinary, oldMode, newMode, _similarity, hunks, IsTruncated);
        }

        // One encoding per file: UTF-8 when every line is valid UTF-8, else the fallback code page.
        private List<DiffHunk> BuildHunks(ReadOnlySpan<byte> output, int fallbackCodePage)
        {
            var isUtf8 = true;
            foreach (var hunk in Hunks)
            {
                isUtf8 &= Utf8.IsValid(output.Slice(hunk.HeaderStart, hunk.HeaderLength));
                foreach (var line in hunk.Lines)
                    isUtf8 &= Utf8.IsValid(output.Slice(line.Start, line.Length));
            }
            var encoding = isUtf8 ? Encoding.UTF8 : TextDecoding.Fallback(fallbackCodePage);

            var hunks = new List<DiffHunk>(Hunks.Count);
            foreach (var hunk in Hunks)
            {
                var lines = new DiffLine[hunk.Lines.Count];
                for (var i = 0; i < lines.Length; i++)
                {
                    var raw = hunk.Lines[i];
                    lines[i] = new DiffLine(
                        raw.Kind,
                        raw.OldLine,
                        raw.NewLine,
                        encoding.GetString(output.Slice(raw.Start, raw.Length))
                    );
                }
                var header = encoding.GetString(output.Slice(hunk.HeaderStart, hunk.HeaderLength));
                hunks.Add(new DiffHunk(hunk.OldStart, hunk.OldCount, hunk.NewStart, hunk.NewCount, header, lines));
            }
            return hunks;
        }

        private static string Text(ReadOnlySpan<byte> value) => Encoding.UTF8.GetString(value).Trim();

        private static int? Percent(ReadOnlySpan<byte> value)
        {
            var end = value.IndexOf((byte)'%');
            return int.TryParse(end < 0 ? value : value[..end], NumberStyles.None, CultureInfo.InvariantCulture, out var percent)
                ? percent
                : null;
        }

        // "--- a/name" or "+++ b/name"; git appends a tab when the name holds a space, and /dev/null means no file.
        private static string? PatchPath(ReadOnlySpan<byte> value)
        {
            if (value.EndsWith("\t"u8))
                value = value[..^1];
            if (value.SequenceEqual("/dev/null"u8))
                return null;
            return StripPrefix(GitQuotedPath.Read(value));
        }

        private static (string? Old, string? New) ParseHeaderNames(ReadOnlySpan<byte> text)
        {
            if (text.IsEmpty)
                return (null, null);

            if (text[0] == (byte)'"')
            {
                if (!GitQuotedPath.TryUnquote(text, out var quotedOld, out var used))
                    return (null, null);
                var rest = text[used..];
                return rest.Length > 1 && rest[0] == (byte)' '
                    ? (StripPrefix(quotedOld), StripPrefix(GitQuotedPath.Read(rest[1..])))
                    : (StripPrefix(quotedOld), null);
            }

            // A quoted new name never contains an unescaped '"', so the last ' "' opens it.
            if (text[^1] == (byte)'"')
            {
                var open = text.LastIndexOf(" \""u8);
                if (open > 0 && GitQuotedPath.TryUnquote(text[(open + 1)..], out var quotedNew, out var used))
                {
                    if (used == text.Length - open - 1)
                        return (StripPrefix(Encoding.UTF8.GetString(text[..open])), StripPrefix(quotedNew));
                }
            }

            // Unquoted "a/X b/X" names the same X twice, so the separating space sits exactly in the middle.
            if (text.Length % 2 == 1)
            {
                var half = text.Length / 2;
                if (
                    text[half] == (byte)' '
                    && text.StartsWith("a/"u8)
                    && text[(half + 1)..].StartsWith("b/"u8)
                    && text[2..half].SequenceEqual(text[(half + 3)..])
                )
                {
                    var name = Encoding.UTF8.GetString(text[2..half]);
                    return (name, name);
                }
            }

            var separator = text.IndexOf(" b/"u8);
            return separator < 0
                ? (null, null)
                : (StripPrefix(Encoding.UTF8.GetString(text[..separator])), Encoding.UTF8.GetString(text[(separator + 3)..]));
        }

        private static string StripPrefix(string path) =>
            path.StartsWith("a/", StringComparison.Ordinal) || path.StartsWith("b/", StringComparison.Ordinal) ? path[2..] : path;
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.UnifiedDiffParserTests`
Expected: PASS, 13 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Diff/UnifiedDiffParser.cs tests/Darkraise.Tests/Git/UnifiedDiffParserTests.cs
git add src/Darkraise/Git/Diff/UnifiedDiffParser.cs tests/Darkraise.Tests/Git/UnifiedDiffParserTests.cs
git commit -m "feat(git): parse unified diffs"
```

---

### Task 5: Commit and range diffs

**Files:**
- Create: `src/Darkraise/Git/Diff/GitDiff.cs`
- Test: `tests/Darkraise.Tests/Git/GitDiffTests.cs`

**Interfaces:**
- Consumes: `UnifiedDiffParser` (Task 4); `DiffOptions`, `FileDiff` (Task 3); F0's `GitRunner`, `GitInvocation`, `GitCommandException`, `RepositoryLayout`, `RepositoryLocator`, `CommitInfo`, `GitLog`, `LogQuery`, `FileChange`, `NameStatusParser`, `GitTestEnvironment`
- Produces: `GitDiff` (Contracts, Task 5)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitDiffTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class GitDiffTests : IDisposable
{
    private static readonly DiffOptions Defaults = new();

    private readonly GitTestEnvironment _environment = new();

    private async Task<(RepositoryLayout Layout, CommitInfo Commit)> CommitAsync(string repository, string revision = "HEAD")
    {
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        CommitInfo? commit = null;
        await foreach (var item in GitLog.ReadAsync(_environment.Runner, open.Layout, new LogQuery([revision], MaxCount: 1)))
            commit = item;
        Assert.NotNull(commit);
        return (open.Layout, commit);
    }

    private static async Task WriteAsync(string repository, string relativePath, byte[] content)
    {
        var file = Path.Combine(repository, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, content);
    }

    // One commit with every kind of change the parser has to tell apart.
    private async Task<string> BuildChangesAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "file with space.txt", "line1\nline2\nline3\n"u8.ToArray());
        await WriteAsync(repository, "crlf.txt", "x\r\ny\r\n"u8.ToArray());
        await WriteAsync(repository, "nonl.txt", "no newline"u8.ToArray());
        await WriteAsync(repository, "bin.dat", [0, 1, 2, 3]);
        await WriteAsync(repository, "tài liệu/ghi chú.md", Encoding.UTF8.GetBytes("xin chào\n"));
        await WriteAsync(
            repository,
            "big.txt",
            Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(1, 30).Select(i => $"{i}\n")))
        );
        await WriteAsync(repository, "mode.sh", "echo\n"u8.ToArray());
        await WriteAsync(repository, "gone.txt", "bye\n"u8.ToArray());
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "base");

        await WriteAsync(repository, "file with space.txt", "line1\nline2 changed\nline3\nline4\n"u8.ToArray());
        await WriteAsync(repository, "crlf.txt", "x\r\nY\r\n"u8.ToArray());
        await WriteAsync(repository, "nonl.txt", "no newline changed"u8.ToArray());
        await WriteAsync(repository, "bin.dat", [0, 1, 2, 4]);
        await WriteAsync(repository, "tài liệu/ghi chú.md", Encoding.UTF8.GetBytes("xin chào thế giới\n"));
        await _environment.GitAsync(repository, "mv", "big.txt", "moved.txt");
        await WriteAsync(
            repository,
            "moved.txt",
            Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(1, 30).Select(i => i == 15 ? "fifteen\n" : $"{i}\n")))
        );
        await _environment.GitAsync(repository, "update-index", "--chmod=+x", "mode.sh");
        await _environment.GitAsync(repository, "rm", "-q", "gone.txt");
        await WriteAsync(repository, "new.txt", "fresh\n"u8.ToArray());
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "change everything");
        return repository;
    }

    private static FileDiff Find(IReadOnlyList<FileDiff> files, string path) =>
        Assert.Single(files, file => (file.NewPath ?? file.OldPath) == path);

    [Fact]
    public async Task A_commit_diff_reports_every_kind_of_change()
    {
        var (layout, commit) = await CommitAsync(await BuildChangesAsync());

        var files = await GitDiff.ReadCommitAsync(_environment.Runner, layout, commit, Defaults);

        Assert.Equal(9, files.Count);
        Assert.Equal(
            new[] { "line1", "line2", "line2 changed", "line3", "line4" },
            Find(files, "file with space.txt").Hunks[0].Lines.Select(line => line.Text)
        );
        Assert.Equal(new[] { "x\r", "y\r", "Y\r" }, Find(files, "crlf.txt").Hunks[0].Lines.Select(line => line.Text));
        Assert.Equal(
            new[] { DiffLineKind.Deleted, DiffLineKind.NoNewlineMarker, DiffLineKind.Added, DiffLineKind.NoNewlineMarker },
            Find(files, "nonl.txt").Hunks[0].Lines.Select(line => line.Kind)
        );
        Assert.True(Find(files, "bin.dat").IsBinary);
        Assert.Empty(Find(files, "bin.dat").Hunks);
        Assert.Equal("xin chào thế giới", Find(files, "tài liệu/ghi chú.md").Hunks[0].Lines[^1].Text);
        var moved = Find(files, "moved.txt");
        Assert.Equal((ChangeKind.Renamed, "big.txt"), (moved.Kind, moved.OldPath));
        Assert.True(moved.Similarity is > 50 and < 100, $"similarity {moved.Similarity}");
        Assert.Equal(("100644", "100755"), (Find(files, "mode.sh").OldMode, Find(files, "mode.sh").NewMode));
        Assert.Equal((ChangeKind.Deleted, null), (Find(files, "gone.txt").Kind, Find(files, "gone.txt").NewPath));
        Assert.Equal((ChangeKind.Added, null), (Find(files, "new.txt").Kind, Find(files, "new.txt").OldPath));
    }

    [Fact]
    public async Task A_single_file_diff_keeps_rename_detection()
    {
        var (layout, commit) = await CommitAsync(await BuildChangesAsync());

        var moved = await GitDiff.ReadCommitFileAsync(_environment.Runner, layout, commit, "moved.txt", Defaults);
        var gone = await GitDiff.ReadCommitFileAsync(_environment.Runner, layout, commit, "gone.txt", Defaults);

        Assert.NotNull(moved);
        Assert.Equal((ChangeKind.Renamed, "big.txt", "moved.txt"), (moved.Kind, moved.OldPath, moved.NewPath));
        var hunk = Assert.Single(moved.Hunks);
        Assert.Contains(new DiffLine(DiffLineKind.Deleted, 15, null, "15"), hunk.Lines);
        Assert.Contains(new DiffLine(DiffLineKind.Added, null, 15, "fifteen"), hunk.Lines);
        Assert.NotNull(gone);
        Assert.Equal((ChangeKind.Deleted, "gone.txt", null), (gone.Kind, gone.OldPath, gone.NewPath));
    }

    [Fact]
    public async Task A_path_the_commit_did_not_touch_has_no_diff()
    {
        var (layout, commit) = await CommitAsync(await BuildChangesAsync());

        Assert.Null(await GitDiff.ReadCommitFileAsync(_environment.Runner, layout, commit, "nonexistent.txt", Defaults));
        Assert.Null(await GitDiff.ReadCommitFileAsync(_environment.Runner, layout, commit, "big.txt", Defaults));
    }

    [Fact]
    public async Task A_root_commit_is_diffed_against_the_empty_tree()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "hello\n", "root");
        var (layout, commit) = await CommitAsync(repository);

        var files = await GitDiff.ReadCommitAsync(_environment.Runner, layout, commit, Defaults);
        var single = await GitDiff.ReadCommitFileAsync(_environment.Runner, layout, commit, "a.txt", Defaults);

        var file = Assert.Single(files);
        Assert.Equal((ChangeKind.Added, null, "a.txt"), (file.Kind, file.OldPath, file.NewPath));
        Assert.Equal(new[] { new DiffLine(DiffLineKind.Added, null, 1, "hello") }, file.Hunks[0].Lines);
        Assert.Equal(ChangeKind.Added, single?.Kind);
    }

    [Fact]
    public async Task Context_lines_and_whitespace_options_reach_git()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var numbers = string.Concat(Enumerable.Range(1, 20).Select(i => $"{i}\n"));
        await _environment.CommitFileAsync(repository, "n.txt", numbers, "numbers");
        await _environment.CommitFileAsync(repository, "n.txt", numbers.Replace("10\n", "ten\n"), "ten");
        await _environment.CommitFileAsync(repository, "w.txt", "a b\n", "spaces");
        await _environment.CommitFileAsync(repository, "w.txt", "a   b\n", "more spaces");
        var (layout, ten) = await CommitAsync(repository, "HEAD~2");
        var (_, spaces) = await CommitAsync(repository, "HEAD");

        var tight = await GitDiff.ReadCommitFileAsync(
            _environment.Runner,
            layout,
            ten,
            "n.txt",
            new DiffOptions { ContextLines = 0 }
        );
        var ignored = await GitDiff.ReadCommitFileAsync(
            _environment.Runner,
            layout,
            spaces,
            "w.txt",
            new DiffOptions { IgnoreWhitespace = true }
        );
        var shown = await GitDiff.ReadCommitFileAsync(_environment.Runner, layout, spaces, "w.txt", Defaults);

        Assert.Equal("@@ -10 +10 @@", Assert.Single(tight!.Hunks).Header);
        Assert.Equal(2, tight.Hunks[0].Lines.Count);
        Assert.NotNull(ignored);
        Assert.Equal((ChangeKind.Modified, "w.txt", "w.txt"), (ignored.Kind, ignored.OldPath, ignored.NewPath));
        Assert.Empty(ignored.Hunks);
        Assert.Single(shown!.Hunks);
    }

    [Fact]
    public async Task A_large_file_is_truncated_at_the_line_limit()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(
            repository,
            "large.txt",
            string.Concat(Enumerable.Range(1, 100).Select(i => $"{i}\n")),
            "large"
        );
        var (layout, commit) = await CommitAsync(repository);

        var limited = await GitDiff.ReadCommitFileAsync(
            _environment.Runner,
            layout,
            commit,
            "large.txt",
            new DiffOptions { MaxLines = 50 }
        );
        var full = await GitDiff.ReadCommitFileAsync(
            _environment.Runner,
            layout,
            commit,
            "large.txt",
            new DiffOptions { MaxLines = int.MaxValue }
        );

        Assert.True(limited!.IsTruncated);
        Assert.Empty(limited.Hunks);
        Assert.False(full!.IsTruncated);
        Assert.Equal(100, full.Hunks[0].Lines.Count);
    }

    [Fact]
    public async Task Type_changes_and_submodules_are_read()
    {
        var library = await _environment.InitRepositoryAsync("library");
        await _environment.CommitFileAsync(library, "lib.txt", "lib", "library");
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "hello\n", "file");
        var hash = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["hash-object", "-w", "--stdin"])
            {
                IsRead = false,
                StandardInput = "target"u8.ToArray(),
            }
        );
        var target = hash.OutputText.Trim();
        await _environment.GitAsync(repository, "rm", "-q", "--cached", "f.txt");
        await _environment.GitAsync(repository, "update-index", "--add", "--cacheinfo", $"120000,{target},f.txt");
        await _environment.GitAsync(repository, "submodule", "add", "-q", library, "mod");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "symlink and submodule");
        var (layout, commit) = await CommitAsync(repository);

        var files = await GitDiff.ReadCommitAsync(_environment.Runner, layout, commit, Defaults);
        var single = await GitDiff.ReadCommitFileAsync(_environment.Runner, layout, commit, "f.txt", Defaults);

        var typeChange = Find(files, "f.txt");
        Assert.Equal((ChangeKind.TypeChanged, "100644", "120000"), (typeChange.Kind, typeChange.OldMode, typeChange.NewMode));
        Assert.Equal(ChangeKind.TypeChanged, single?.Kind);
        var submodule = Find(files, "mod");
        Assert.Equal((ChangeKind.Added, "160000"), (submodule.Kind, submodule.NewMode));
        Assert.StartsWith("Subproject commit ", submodule.Hunks[0].Lines[0].Text);
    }

    [Fact]
    public async Task A_range_diff_compares_two_revisions()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.CommitFileAsync(repository, "a.txt", "2\n", "two");
        await _environment.CommitFileAsync(repository, "b.txt", "b\n", "three");
        var (layout, _) = await CommitAsync(repository);

        var files = await GitDiff.ReadRangeAsync(_environment.Runner, layout, "HEAD~2", "HEAD", Defaults);

        Assert.Equal(new[] { "a.txt", "b.txt" }, files.Select(file => file.NewPath));
        Assert.Equal(new[] { "1", "2" }, files[0].Hunks[0].Lines.Select(line => line.Text));
        await Assert.ThrowsAsync<GitCommandException>(() =>
            GitDiff.ReadRangeAsync(_environment.Runner, layout, "no-such-ref", "HEAD", Defaults)
        );
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitDiffTests`
Expected: build fails with CS0103 (`GitDiff` does not exist in the current context).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Diff/GitDiff.cs`:

```csharp
using System.Globalization;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Git.Diff;

// Commit and range diffs use the diff-tree plumbing command, which ignores the user's diff.* settings
// (noprefix, external drivers, textconv, submodule=log) that would change the patch format.
public static class GitDiff
{
    public static async Task<FileDiff?> ReadCommitFileAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CommitInfo commit,
        string path,
        DiffOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);

        // Rename detection needs both sides inside the pathspec, so find the change (and its old path) first.
        var changes = await RunAsync(
                runner,
                layout,
                ["diff-tree", "-r", "-z", "--name-status", "-M", .. CommitRange(commit)],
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
        if (change is null)
            return null;

        string[] pathspec = change.OldPath is { } oldPath ? [oldPath, change.Path] : [change.Path];
        var patch = await RunAsync(
                runner,
                layout,
                [.. PatchArguments(options), .. CommitRange(commit), .. Literal(pathspec)],
                cancellationToken
            )
            .ConfigureAwait(false);
        foreach (var diff in UnifiedDiffParser.Parse(patch, options))
        {
            if ((diff.NewPath ?? diff.OldPath) == change.Path)
                return diff;
        }

        // With IgnoreWhitespace, diff-tree prints nothing at all for a whitespace-only change.
        return new FileDiff(
            change.Kind == ChangeKind.Added ? null : change.OldPath ?? change.Path,
            change.Kind == ChangeKind.Deleted ? null : change.Path,
            change.Kind,
            false,
            null,
            null,
            change.Similarity,
            [],
            false
        );
    }

    public static async Task<IReadOnlyList<FileDiff>> ReadCommitAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CommitInfo commit,
        DiffOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(options);

        var patch = await RunAsync(runner, layout, [.. PatchArguments(options), .. CommitRange(commit)], cancellationToken)
            .ConfigureAwait(false);
        return UnifiedDiffParser.Parse(patch, options);
    }

    public static async Task<IReadOnlyList<FileDiff>> ReadRangeAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string fromRevision,
        string toRevision,
        DiffOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(fromRevision);
        ArgumentNullException.ThrowIfNull(toRevision);
        ArgumentNullException.ThrowIfNull(options);

        var patch = await RunAsync(
                runner,
                layout,
                [.. PatchArguments(options), "--end-of-options", fromRevision, toRevision],
                cancellationToken
            )
            .ConfigureAwait(false);
        return UnifiedDiffParser.Parse(patch, options);
    }

    internal static string[] PatchArguments(DiffOptions options)
    {
        var context = "-U" + Math.Max(0, options.ContextLines).ToString(CultureInfo.InvariantCulture);
        return options.IgnoreWhitespace
            ? ["diff-tree", "-r", "-p", "-M", "--no-color", context, "-w"]
            : ["diff-tree", "-r", "-p", "-M", "--no-color", context];
    }

    // Changes are against the first parent, and a root commit against the empty tree, as in GitCommitDetails.
    private static string[] CommitRange(CommitInfo commit) =>
        commit.Parents.Count == 0 ? ["--root", "--no-commit-id", commit.Sha] : [commit.Parents[0], commit.Sha];

    private static IEnumerable<string> Literal(IEnumerable<string> paths)
    {
        yield return "--";
        foreach (var path in paths)
            yield return ":(literal)" + path;
    }

    private static async Task<byte[]> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        var result = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments), cancellationToken)
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return result.StandardOutput;
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitDiffTests`
Expected: PASS, 8 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Diff/GitDiff.cs tests/Darkraise.Tests/Git/GitDiffTests.cs
git add src/Darkraise/Git/Diff/GitDiff.cs tests/Darkraise.Tests/Git/GitDiffTests.cs
git commit -m "feat(git): read commit and range diffs"
```

---

### Task 6: Blame

**Files:**
- Create: `src/Darkraise/Git/Blame/GitBlame.cs`
- Test: `tests/Darkraise.Tests/Git/GitBlameTests.cs`

**Interfaces:**
- Consumes: `TextDecoding` (Task 2); F0's `GitRunner`, `GitInvocation`, `GitCommandException`, `RepositoryLayout`, `RepositoryLocator`, `GitSignature`, `GitTestEnvironment`
- Produces: `BlameLine`, `GitBlame`, `BlamePorcelainParser` (Contracts, Task 6)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitBlameTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Blame;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Tests.Git;

public sealed class GitBlameTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    [Fact]
    public async Task Each_line_names_the_commit_that_last_changed_it()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(
            repository,
            ".mailmap",
            "New Name <new@example.com> Old Name <old@example.com>\n",
            "add mailmap"
        );
        var first = await _environment.CommitFileAsync(
            repository,
            "f.txt",
            "a\nb\nc\n",
            "first",
            "--author=Old Name <old@example.com>",
            "--date=2026-10-04T20:53:36+07:00"
        );
        var second = await _environment.CommitFileAsync(repository, "f.txt", "a\nB\nc\nd\n", "second subject");
        var layout = await LayoutAsync(repository);

        var lines = await GitBlame.ReadAsync(_environment.Runner, layout, "f.txt");

        Assert.Equal(new[] { 1, 2, 3, 4 }, lines.Select(line => line.LineNumber));
        Assert.Equal(new[] { first, second, first, second }, lines.Select(line => line.Sha));
        Assert.Equal(new[] { "a", "B", "c", "d" }, lines.Select(line => line.Text));
        Assert.Equal(new[] { "first", "second subject", "first", "second subject" }, lines.Select(line => line.Summary));
        Assert.Equal("New Name", lines[0].Author.Name);
        Assert.Equal("new@example.com", lines[2].Author.Email);
        Assert.Equal(new DateTimeOffset(2026, 10, 4, 20, 53, 36, TimeSpan.FromHours(7)), lines[0].Author.When);
        Assert.Equal(TimeSpan.FromHours(7), lines[0].Author.When.Offset);
        Assert.Equal("Darkraise Test", lines[1].Author.Name);
    }

    [Fact]
    public async Task An_older_revision_unicode_and_crlf_content_are_read()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(
            repository,
            "tài liệu/ghi chú.md",
            "xin chào\r\nthế giới\r\n",
            "Thêm ghi chú",
            "--author=Đạt <dat@example.com>"
        );
        await _environment.CommitFileAsync(repository, "tài liệu/ghi chú.md", "replaced\n", "replace");
        var layout = await LayoutAsync(repository);

        var lines = await GitBlame.ReadAsync(_environment.Runner, layout, "tài liệu/ghi chú.md", "HEAD~1");

        Assert.Equal(new[] { "xin chào", "thế giới" }, lines.Select(line => line.Text));
        Assert.All(lines, line => Assert.Equal("Đạt", line.Author.Name));
        Assert.All(lines, line => Assert.Equal("Thêm ghi chú", line.Summary));
    }

    [Fact]
    public async Task A_missing_path_throws()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        var layout = await LayoutAsync(repository);

        await Assert.ThrowsAsync<GitCommandException>(() => GitBlame.ReadAsync(_environment.Runner, layout, "missing.txt"));
    }

    [Fact]
    public void The_parser_reuses_commit_fields_that_appear_only_once()
    {
        const string first = "973fd9d9da64061217c2c38ce98a93150a82bb9e";
        const string second = "7fa6d74a866c12db8f228fde730807a395ece470";
        var output =
            $"{first} 1 1 1\nauthor New Name\nauthor-mail <new@example.com>\nauthor-time 1791122016\nauthor-tz +0700\n"
            + "committer Darkraise Test\ncommitter-mail <test@darkraise.invalid>\ncommitter-time 1791214806\ncommitter-tz +0700\n"
            + "summary first\nboundary\nfilename f.txt\n\ta\n"
            + $"{second} 2 2 1\nauthor Darkraise Test\nauthor-mail <test@darkraise.invalid>\nauthor-time 1791214806\nauthor-tz -0130\n"
            + "committer Darkraise Test\ncommitter-mail <test@darkraise.invalid>\ncommitter-time 1791214806\ncommitter-tz +0700\n"
            + $"summary second subject\nprevious {first} f.txt\nfilename f.txt\n\tB\r\n"
            + $"{first} 3 3 2\n\tc\n{first} 4 4\n\t\n";

        var lines = BlamePorcelainParser.Parse(Encoding.UTF8.GetBytes(output), 1252);

        Assert.Equal(new[] { 1, 2, 3, 4 }, lines.Select(line => line.LineNumber));
        Assert.Equal(new[] { "a", "B", "c", "" }, lines.Select(line => line.Text));
        Assert.Equal(new[] { first, second, first, first }, lines.Select(line => line.Sha));
        Assert.Equal("first", lines[3].Summary);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1791214806).ToOffset(new TimeSpan(-1, -30, 0)), lines[1].Author.When);
    }

    [Fact]
    public void Content_that_is_not_utf8_uses_the_fallback_code_page()
    {
        var header = Encoding.UTF8.GetBytes(
            "973fd9d9da64061217c2c38ce98a93150a82bb9e 1 1 1\nauthor A\nauthor-mail <a@b>\nauthor-time 0\nauthor-tz +0000\nsummary s\n\tcaf"
        );

        var lines = BlamePorcelainParser.Parse([.. header, 0xE9, (byte)'\n'], 1252);

        Assert.Equal("café", Assert.Single(lines).Text);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitBlameTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Blame` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Blame/GitBlame.cs`:

```csharp
using System.Globalization;
using System.Text;
using System.Text.Unicode;
using Darkraise.Git.Diff;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Git.Blame;

public sealed record BlameLine(int LineNumber, string Sha, GitSignature Author, string Summary, string Text);

public static class GitBlame
{
    public static async Task<IReadOnlyList<BlameLine>> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        string revision = "HEAD",
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(revision);

        var result = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["blame", "--porcelain", revision, "--", path]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return BlamePorcelainParser.Parse(result.StandardOutput, TextDecoding.DefaultFallbackCodePage);
    }
}

// --porcelain prints a commit's author and summary only the first time the commit appears, so they are
// remembered by SHA. Every line starts with "<sha> <original line> <final line>[ <group size>]" and its
// content follows on a line that starts with a tab.
internal static class BlamePorcelainParser
{
    private sealed class CommitFields
    {
        public string Author = "";
        public string Email = "";
        public long Time;
        public TimeSpan Offset;
        public string Summary = "";
    }

    internal static IReadOnlyList<BlameLine> Parse(ReadOnlySpan<byte> output, int fallbackCodePage)
    {
        var commits = new Dictionary<string, CommitFields>(StringComparer.Ordinal);
        var pending = new List<(int LineNumber, string Sha, int Start, int Length)>();
        CommitFields? current = null;
        string? currentSha = null;
        var currentLine = 0;
        var isUtf8 = true;

        var position = 0;
        while (position < output.Length)
        {
            var start = position;
            var newline = output[start..].IndexOf((byte)'\n');
            var length = newline < 0 ? output.Length - start : newline;
            position = newline < 0 ? output.Length : start + length + 1;
            var line = output.Slice(start, length);

            if (line.IsEmpty)
                continue;
            if (line[0] == (byte)'\t')
            {
                if (currentSha is null)
                    throw new FormatException("A blame content line came before its header.");
                var content = line[1..];
                if (content.EndsWith("\r"u8))
                    content = content[..^1];
                isUtf8 &= Utf8.IsValid(content);
                pending.Add((currentLine, currentSha, start + 1, content.Length));
                continue;
            }
            if (current is null || currentSha is null || IsHeader(line))
            {
                var fields = Encoding.ASCII.GetString(line).Split(' ');
                if (
                    fields.Length < 3
                    || !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out currentLine)
                )
                    throw new FormatException($"Unexpected blame header: {Encoding.UTF8.GetString(line)}");
                currentSha = fields[0];
                if (!commits.TryGetValue(currentSha, out current))
                {
                    current = new CommitFields();
                    commits.Add(currentSha, current);
                }
                continue;
            }

            var space = line.IndexOf((byte)' ');
            var key = Encoding.ASCII.GetString(space < 0 ? line : line[..space]);
            var value = space < 0 ? "" : Encoding.UTF8.GetString(line[(space + 1)..]);
            switch (key)
            {
                case "author":
                    current.Author = value;
                    break;
                case "author-mail":
                    current.Email = value.Trim('<', '>');
                    break;
                case "author-time":
                    current.Time = long.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
                    break;
                case "author-tz":
                    current.Offset = ParseOffset(value);
                    break;
                case "summary":
                    current.Summary = value;
                    break;
            }
        }

        var encoding = isUtf8 ? Encoding.UTF8 : TextDecoding.Fallback(fallbackCodePage);
        var lines = new BlameLine[pending.Count];
        for (var i = 0; i < lines.Length; i++)
        {
            var (lineNumber, sha, start, length) = pending[i];
            var fields = commits[sha];
            var author = new GitSignature(
                fields.Author,
                fields.Email,
                DateTimeOffset.FromUnixTimeSeconds(fields.Time).ToOffset(fields.Offset)
            );
            lines[i] = new BlameLine(lineNumber, sha, author, fields.Summary, encoding.GetString(output.Slice(start, length)));
        }
        return lines;
    }

    // A header starts with a full hexadecimal object id followed by a space.
    private static bool IsHeader(ReadOnlySpan<byte> line)
    {
        var space = line.IndexOf((byte)' ');
        if (space is not (40 or 64))
            return false;
        foreach (var value in line[..space])
        {
            if (value is not ((>= (byte)'0' and <= (byte)'9') or (>= (byte)'a' and <= (byte)'f')))
                return false;
        }
        return true;
    }

    private static TimeSpan ParseOffset(string value)
    {
        if (value.Length != 5 || (value[0] != '+' && value[0] != '-'))
            return TimeSpan.Zero;
        var hours = int.Parse(value.AsSpan(1, 2), NumberStyles.None, CultureInfo.InvariantCulture);
        var minutes = int.Parse(value.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture);
        var offset = new TimeSpan(hours, minutes, 0);
        return value[0] == '-' ? -offset : offset;
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitBlameTests`
Expected: PASS, 5 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Blame/GitBlame.cs tests/Darkraise.Tests/Git/GitBlameTests.cs
git add src/Darkraise/Git/Blame/GitBlame.cs tests/Darkraise.Tests/Git/GitBlameTests.cs
git commit -m "feat(git): read blame from porcelain output"
```

---

### Task 7: Trees and blobs

**Files:**
- Create: `src/Darkraise/Git/Trees/GitTree.cs`
- Test: `tests/Darkraise.Tests/Git/GitTreeTests.cs`

**Interfaces:**
- Consumes: F0's `GitRunner`, `GitInvocation`, `GitCommandException`, `RepositoryLayout`, `RepositoryLocator`, `GitTestEnvironment`
- Produces: `GitObjectKind`, `TreeEntry`, `GitTree` (Contracts, Task 7)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitTreeTests.cs`:

```csharp
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Trees;

namespace Darkraise.Tests.Git;

public sealed class GitTreeTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private async Task<string> BuildTreeAsync()
    {
        var library = await _environment.InitRepositoryAsync("library");
        await _environment.CommitFileAsync(library, "lib.txt", "lib", "library");
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "12345", "a");
        await _environment.CommitFileAsync(repository, "dir a/one.txt", "1", "one");
        await _environment.CommitFileAsync(repository, "dir a/inner/two.txt", "22", "two");
        await _environment.CommitFileAsync(repository, "tài liệu/ghi chú.md", "xin chào", "vi");
        await _environment.GitAsync(repository, "submodule", "add", "-q", library, "mod");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "submodule");
        return repository;
    }

    [Fact]
    public async Task The_root_lists_blobs_trees_and_submodules()
    {
        var repository = await BuildTreeAsync();
        var layout = await LayoutAsync(repository);

        var entries = await GitTree.ListAsync(_environment.Runner, layout, "HEAD");

        Assert.Equal(new[] { ".gitmodules", "a.txt", "dir a", "mod", "tài liệu" }, entries.Select(entry => entry.Path));
        var file = entries[1];
        Assert.Equal(("100644", GitObjectKind.Blob, 5L), (file.Mode, file.Kind, file.Size));
        Assert.Equal(await _environment.GitAsync(repository, "rev-parse", "HEAD:a.txt"), file.Sha);
        Assert.Equal(("040000", GitObjectKind.Tree, (long?)null), (entries[2].Mode, entries[2].Kind, entries[2].Size));
        Assert.Equal(("160000", GitObjectKind.Commit, (long?)null), (entries[3].Mode, entries[3].Kind, entries[3].Size));
    }

    [Fact]
    public async Task A_directory_lists_its_entries_with_full_paths()
    {
        var layout = await LayoutAsync(await BuildTreeAsync());

        var direct = await GitTree.ListAsync(_environment.Runner, layout, "HEAD", "dir a");
        var slashed = await GitTree.ListAsync(_environment.Runner, layout, "HEAD", "dir a/");
        var unicode = await GitTree.ListAsync(_environment.Runner, layout, "HEAD", "tài liệu");

        Assert.Equal(new[] { "dir a/inner", "dir a/one.txt" }, direct.Select(entry => entry.Path));
        Assert.Equal(direct, slashed);
        Assert.Equal(new[] { "tài liệu/ghi chú.md" }, unicode.Select(entry => entry.Path));
    }

    [Fact]
    public async Task Recursive_listing_returns_files_only()
    {
        var layout = await LayoutAsync(await BuildTreeAsync());

        var all = await GitTree.ListAsync(_environment.Runner, layout, "HEAD", recursive: true);
        var under = await GitTree.ListAsync(_environment.Runner, layout, "HEAD", "dir a", recursive: true);

        Assert.Equal(
            new[] { ".gitmodules", "a.txt", "dir a/inner/two.txt", "dir a/one.txt", "mod", "tài liệu/ghi chú.md" },
            all.Select(entry => entry.Path)
        );
        Assert.Equal(new[] { "dir a/inner/two.txt", "dir a/one.txt" }, under.Select(entry => entry.Path));
    }

    [Fact]
    public async Task An_older_revision_and_a_missing_directory_are_handled()
    {
        var layout = await LayoutAsync(await BuildTreeAsync());

        var old = await GitTree.ListAsync(_environment.Runner, layout, "HEAD~4");
        var missing = await GitTree.ListAsync(_environment.Runner, layout, "HEAD", "no-such-dir");

        Assert.Equal(new[] { "a.txt" }, old.Select(entry => entry.Path));
        Assert.Empty(missing);
        await Assert.ThrowsAsync<GitCommandException>(() => GitTree.ListAsync(_environment.Runner, layout, "no-such-ref"));
    }

    [Fact]
    public async Task Blobs_are_returned_byte_for_byte()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        byte[] binary = [0, 1, 2, 0xFF, 13, 10];
        await File.WriteAllBytesAsync(Path.Combine(repository, "bin.dat"), binary);
        await File.WriteAllTextAsync(Path.Combine(repository, "crlf.txt"), "x\r\ny\r\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "files");
        await _environment.CommitFileAsync(repository, "crlf.txt", "changed", "change");
        var layout = await LayoutAsync(repository);

        Assert.Equal(binary, await GitTree.ReadBlobAsync(_environment.Runner, layout, "HEAD", "bin.dat"));
        Assert.Equal("x\r\ny\r\n"u8.ToArray(), await GitTree.ReadBlobAsync(_environment.Runner, layout, "HEAD~1", "crlf.txt"));
        await Assert.ThrowsAsync<GitCommandException>(() =>
            GitTree.ReadBlobAsync(_environment.Runner, layout, "HEAD", "missing.txt")
        );
    }

    [Fact]
    public void Records_parse_mode_kind_sha_size_and_a_path_with_a_tab()
    {
        var entries = GitTree.Parse(
            "100644 blob bca70f35318f31dd1d1d1d2d2e64c19b880899ff       2\tnew\tname.txt\0040000 tree c5486ad88cd1e112deacc4bffa778c3e6868a3e4       -\tdir a\0"u8
        );

        Assert.Equal(
            new[]
            {
                new TreeEntry("100644", GitObjectKind.Blob, "bca70f35318f31dd1d1d1d2d2e64c19b880899ff", "new\tname.txt", 2),
                new TreeEntry("040000", GitObjectKind.Tree, "c5486ad88cd1e112deacc4bffa778c3e6868a3e4", "dir a", null),
            },
            entries
        );
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitTreeTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Trees` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Trees/GitTree.cs`:

```csharp
using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Trees;

public enum GitObjectKind
{
    Blob,
    Tree,
    Commit,
}

public sealed record TreeEntry(string Mode, GitObjectKind Kind, string Sha, string Path, long? Size);

public static class GitTree
{
    // path names a directory whose entries are listed (null for the root); entry paths are always from the root.
    // recursive lists every file below it (blobs and submodule commits, no tree entries), as ls-tree -r does.
    public static async Task<IReadOnlyList<TreeEntry>> ListAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string revision,
        string? path = null,
        bool recursive = false,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(revision);

        var arguments = new List<string> { "ls-tree", "-z", "-l" };
        if (recursive)
            arguments.Add("-r");
        arguments.Add("--end-of-options");
        arguments.Add(revision);
        var directory = path?.Replace('\\', '/').Trim('/');
        if (!string.IsNullOrEmpty(directory))
        {
            arguments.Add("--");
            arguments.Add(directory + "/");
        }

        var result = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments), cancellationToken)
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return Parse(result.StandardOutput);
    }

    public static async Task<byte[]> ReadBlobAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string revision,
        string path,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentNullException.ThrowIfNull(path);

        var result = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["cat-file", "blob", revision + ":" + path.Replace('\\', '/')]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return result.StandardOutput;
    }

    // Each record is "<mode> <type> <sha> <padded size>\t<path>", NUL-terminated; size is "-" for trees and commits.
    internal static IReadOnlyList<TreeEntry> Parse(ReadOnlySpan<byte> output)
    {
        var entries = new List<TreeEntry>();
        foreach (var record in Encoding.UTF8.GetString(output).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = record.IndexOf('\t');
            if (tab < 0)
                throw new FormatException($"Unexpected ls-tree record: {record}");
            var fields = record[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 4)
                throw new FormatException($"Unexpected ls-tree record: {record}");

            var kind = fields[1] switch
            {
                "blob" => GitObjectKind.Blob,
                "tree" => GitObjectKind.Tree,
                "commit" => GitObjectKind.Commit,
                _ => throw new FormatException($"Unexpected ls-tree object type: {fields[1]}"),
            };
            long? size = long.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null;
            entries.Add(new TreeEntry(fields[0], kind, fields[2], record[(tab + 1)..], size));
        }
        return entries;
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitTreeTests`
Expected: PASS, 6 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Trees/GitTree.cs tests/Darkraise.Tests/Git/GitTreeTests.cs
git add src/Darkraise/Git/Trees/GitTree.cs tests/Darkraise.Tests/Git/GitTreeTests.cs
git commit -m "feat(git): list trees and read blobs"
```

---

### Task 8: Branch and remote listings

**Files:**
- Create: `src/Darkraise/Git/Listing/BranchListing.cs`
- Test: `tests/Darkraise.Tests/Git/BranchListingTests.cs`

**Interfaces:**
- Consumes: F0's `GitRunner`, `GitInvocation`, `GitCommandException`, `RepositoryLayout`, `RepositoryLocator`, `GitTestEnvironment`
- Produces: `BranchInfo`, `RemoteInfo`, `GitListing` (partial) with `BranchesAsync`, `RemotesAsync` and the private helpers `ShortName`, `NormalizePath`, `ReadTextAsync` that Tasks 9 and 10 call (Contracts, Task 8)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

`GitListing` is a `static partial class` so that Tasks 9 and 10 each add their own file; the three private helpers at the bottom of this file are shared by those parts.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/BranchListingTests.cs`:

```csharp
using Darkraise.Git.Layout;
using Darkraise.Git.Listing;

namespace Darkraise.Tests.Git;

public sealed class BranchListingTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private static void AssertSamePath(string expected, string? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(Path.GetFullPath(expected), Path.GetFullPath(actual), ignoreCase: true);
    }

    // origin has main and doomed; the clone tracks both, is one ahead and one behind on main, and doomed is
    // deleted upstream. feature is checked out in a linked worktree.
    private async Task<(string Clone, string Worktree)> BuildCloneAsync()
    {
        var origin = await _environment.InitRepositoryAsync("origin");
        await _environment.CommitFileAsync(origin, "o.txt", "o", "origin");
        await _environment.GitAsync(origin, "branch", "doomed");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", origin, clone);
        await _environment.GitAsync(clone, "branch", "-q", "--track", "doomed", "origin/doomed");
        await _environment.CommitFileAsync(origin, "o.txt", "o2", "origin moved on");
        await _environment.GitAsync(origin, "branch", "-q", "-D", "doomed");
        await _environment.GitAsync(clone, "fetch", "-q", "--prune");
        await _environment.CommitFileAsync(clone, "c.txt", "c", "local work");
        await _environment.GitAsync(clone, "branch", "feature");
        var worktree = Path.Combine(_environment.Root, "wt feature");
        await _environment.GitAsync(clone, "worktree", "add", "-q", worktree, "feature");
        return (clone, worktree);
    }

    [Fact]
    public async Task Local_and_remote_branches_carry_upstream_tracking_and_worktrees()
    {
        var (clone, worktree) = await BuildCloneAsync();
        var layout = await LayoutAsync(clone);

        var branches = await GitListing.BranchesAsync(_environment.Runner, layout);

        Assert.Equal(new[] { "doomed", "feature", "main", "origin/main" }, branches.Select(branch => branch.Name));
        var main = branches[2];
        Assert.Equal(("refs/heads/main", false, true), (main.FullName, main.IsRemote, main.IsHead));
        Assert.Equal(await _environment.GitAsync(clone, "rev-parse", "main"), main.Sha);
        Assert.Equal(("origin/main", 1, 1, false), (main.Upstream, main.Ahead, main.Behind, main.UpstreamGone));
        AssertSamePath(clone, main.WorktreePath);
        var doomed = branches[0];
        Assert.Equal(("origin/doomed", true, false), (doomed.Upstream, doomed.UpstreamGone, doomed.IsHead));
        var feature = branches[1];
        Assert.Null(feature.Upstream);
        AssertSamePath(worktree, feature.WorktreePath);
        var remote = branches[3];
        Assert.Equal(("refs/remotes/origin/main", true, (string?)null), (remote.FullName, remote.IsRemote, remote.WorktreePath));
    }

    [Fact]
    public async Task A_detached_head_marks_no_branch_and_an_empty_repository_has_none()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var empty = await LayoutAsync(repository);
        Assert.Empty(await GitListing.BranchesAsync(_environment.Runner, empty));

        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        await _environment.GitAsync(repository, "checkout", "-q", "--detach");

        var branches = await GitListing.BranchesAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.False(Assert.Single(branches).IsHead);
    }

    [Theory]
    [InlineData("ahead 2, behind 1", 2, 1, false)]
    [InlineData("ahead 3", 3, 0, false)]
    [InlineData("behind 4", 0, 4, false)]
    [InlineData("gone", 0, 0, true)]
    [InlineData("", 0, 0, false)]
    public void Tracking_text_is_parsed(string track, int ahead, int behind, bool gone)
    {
        Assert.Equal((ahead, behind, gone), GitListing.ParseTrack(track));
    }

    [Fact]
    public async Task Remotes_report_fetch_and_push_urls()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.GitAsync(repository, "remote", "add", "origin", "https://example.invalid/r.git");
        await _environment.GitAsync(repository, "remote", "set-url", "--push", "origin", "https://push.example.invalid/r.git");
        await _environment.GitAsync(repository, "remote", "add", "local", Path.Combine(_environment.Root, "with space"));
        await _environment.GitAsync(repository, "config", "remote.bare.fetch", "+refs/heads/*:refs/remotes/bare/*");

        var remotes = await GitListing.RemotesAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.Equal(
            new[]
            {
                new RemoteInfo("bare", null, null),
                new RemoteInfo(
                    "local",
                    Path.Combine(_environment.Root, "with space"),
                    Path.Combine(_environment.Root, "with space")
                ),
                new RemoteInfo("origin", "https://example.invalid/r.git", "https://push.example.invalid/r.git"),
            },
            remotes
        );
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.BranchListingTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Listing` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Listing/BranchListing.cs`:

```csharp
using System.Globalization;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Listing;

public sealed record BranchInfo(
    string Name,
    string FullName,
    bool IsRemote,
    bool IsHead,
    string Sha,
    string? Upstream,
    int Ahead,
    int Behind,
    bool UpstreamGone,
    string? WorktreePath
);

public sealed record RemoteInfo(string Name, string? FetchUrl, string? PushUrl);

public static partial class GitListing
{
    private const string LocalPrefix = "refs/heads/";
    private const string RemotePrefix = "refs/remotes/";

    // Fields are NUL-separated; ref names cannot contain a newline, so each branch is one line.
    private const string BranchFormat =
        "--format=%(refname)%00%(objectname)%00%(HEAD)%00%(upstream)%00%(upstream:track,nobracket)%00%(worktreepath)%00%(symref)";

    public static async Task<IReadOnlyList<BranchInfo>> BranchesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var output = await ReadTextAsync(
                runner,
                layout,
                ["for-each-ref", BranchFormat, "refs/heads", "refs/remotes"],
                cancellationToken
            )
            .ConfigureAwait(false);
        return ParseBranches(output);
    }

    public static async Task<IReadOnlyList<RemoteInfo>> RemotesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var output = await ReadTextAsync(runner, layout, ["remote", "-v"], cancellationToken).ConfigureAwait(false);
        return ParseRemotes(output);
    }

    internal static IReadOnlyList<BranchInfo> ParseBranches(string output)
    {
        var branches = new List<BranchInfo>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split('\0');
            if (fields.Length < 7)
                throw new FormatException($"Unexpected for-each-ref line: {line}");
            // A symbolic ref such as refs/remotes/origin/HEAD only points at another branch.
            if (fields[6].Length > 0)
                continue;

            var fullName = fields[0];
            var isRemote = fullName.StartsWith(RemotePrefix, StringComparison.Ordinal);
            var (ahead, behind, gone) = ParseTrack(fields[4]);
            branches.Add(
                new BranchInfo(
                    ShortName(fullName),
                    fullName,
                    isRemote,
                    fields[2] == "*",
                    fields[1],
                    fields[3].Length == 0 ? null : ShortName(fields[3]),
                    ahead,
                    behind,
                    gone,
                    fields[5].Length == 0 ? null : NormalizePath(fields[5])
                )
            );
        }
        return branches;
    }

    // "ahead 2, behind 1", "ahead 2", "behind 1", "gone", or empty when up to date or without an upstream.
    internal static (int Ahead, int Behind, bool Gone) ParseTrack(string track)
    {
        if (track == "gone")
            return (0, 0, true);
        var ahead = 0;
        var behind = 0;
        foreach (var part in track.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var space = part.IndexOf(' ');
            if (
                space < 0
                || !int.TryParse(part.AsSpan(space + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            )
                continue;
            if (part.StartsWith("ahead", StringComparison.Ordinal))
                ahead = count;
            else if (part.StartsWith("behind", StringComparison.Ordinal))
                behind = count;
        }
        return (ahead, behind, false);
    }

    // "remote -v" prints "<name>\t<url> (fetch)" and "(push)" lines, and "<name>\t" for a remote without a URL.
    internal static IReadOnlyList<RemoteInfo> ParseRemotes(string output)
    {
        var names = new List<string>();
        var fetch = new Dictionary<string, string>(StringComparer.Ordinal);
        var push = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = line.IndexOf('\t');
            var name = tab < 0 ? line : line[..tab];
            if (!names.Contains(name))
                names.Add(name);
            var value = tab < 0 ? "" : line[(tab + 1)..];
            if (value.EndsWith(" (fetch)", StringComparison.Ordinal))
                fetch.TryAdd(name, value[..^" (fetch)".Length]);
            else if (value.EndsWith(" (push)", StringComparison.Ordinal))
                push.TryAdd(name, value[..^" (push)".Length]);
        }
        return names.Select(name => new RemoteInfo(name, fetch.GetValueOrDefault(name), push.GetValueOrDefault(name))).ToArray();
    }

    private static string ShortName(string fullName) =>
        fullName.StartsWith(LocalPrefix, StringComparison.Ordinal) ? fullName[LocalPrefix.Length..]
        : fullName.StartsWith(RemotePrefix, StringComparison.Ordinal) ? fullName[RemotePrefix.Length..]
        : fullName;

    private static string NormalizePath(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static async Task<string> ReadTextAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        var result = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments), cancellationToken)
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return result.OutputText;
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.BranchListingTests`
Expected: PASS, 8 tests (5 theory rows, 3 facts).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Listing/BranchListing.cs tests/Darkraise.Tests/Git/BranchListingTests.cs
git add src/Darkraise/Git/Listing/BranchListing.cs tests/Darkraise.Tests/Git/BranchListingTests.cs
git commit -m "feat(git): list branches and remotes"
```

---

### Task 9: Tag and stash listings

**Files:**
- Create: `src/Darkraise/Git/Listing/TagListing.cs`
- Test: `tests/Darkraise.Tests/Git/TagListingTests.cs`

**Interfaces:**
- Consumes: `GitListing` part and its private `ReadTextAsync` (Task 8); F0's `GitSignature`, `RepositoryLayout`, `RepositoryLocator`, `GitTestEnvironment`
- Produces: `TagInfo`, `StashInfo`, `GitListing.TagsAsync`, `GitListing.StashesAsync` (Contracts, Task 9)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/TagListingTests.cs`:

```csharp
using Darkraise.Git.Layout;
using Darkraise.Git.Listing;

namespace Darkraise.Tests.Git;

public sealed class TagListingTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    [Fact]
    public async Task Lightweight_annotated_and_nested_tags_resolve_to_their_commit()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var commit = await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        await _environment.GitAsync(repository, "tag", "light");
        await _environment.GitAsync(repository, "tag", "-a", "v1", "-m", "Release one\n\nBody line\nSecond line");
        await _environment.GitAsync(repository, "tag", "-a", "v1-outer", "v1", "-m", "Phát hành ✓");
        var layout = await LayoutAsync(repository);

        var tags = await GitListing.TagsAsync(_environment.Runner, layout);

        Assert.Equal(new[] { "light", "v1", "v1-outer" }, tags.Select(tag => tag.Name));
        Assert.Equal(new TagInfo("light", commit, commit, null, null), tags[0]);
        var annotated = tags[1];
        Assert.Equal(await _environment.GitAsync(repository, "rev-parse", "v1"), annotated.Sha);
        Assert.NotEqual(commit, annotated.Sha);
        Assert.Equal(commit, annotated.CommitSha);
        Assert.Equal("Release one\n\nBody line\nSecond line", annotated.Message);
        Assert.Equal(("Darkraise Test", "test@darkraise.invalid"), (annotated.Tagger?.Name, annotated.Tagger?.Email));
        Assert.Equal(commit, tags[2].CommitSha);
        Assert.Equal("Phát hành ✓", tags[2].Message);
    }

    [Fact]
    public async Task A_repository_without_tags_or_stashes_lists_none()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        var layout = await LayoutAsync(repository);

        Assert.Empty(await GitListing.TagsAsync(_environment.Runner, layout));
        Assert.Empty(await GitListing.StashesAsync(_environment.Runner, layout));
    }

    [Fact]
    public void A_tag_still_pointing_at_a_tag_is_marked_for_peeling()
    {
        var output =
            "refs/tags/outer\0aaaa\0tag\0bbbb\0tag\0T\0<t@example.com>\02026-10-05T22:40:23+07:00\0outer\0\0\n"
            + "refs/tags/plain\0cccc\0commit\0\0\0\0\0\0plain subject\0\0\n";

        var tags = GitListing.ParseTags(output, out var unpeeled);

        Assert.Equal(new[] { 0 }, unpeeled);
        Assert.Equal(("outer", "aaaa", "bbbb", "outer"), (tags[0].Name, tags[0].Sha, tags[0].CommitSha, tags[0].Message));
        Assert.Equal(new DateTimeOffset(2026, 10, 5, 22, 40, 23, TimeSpan.FromHours(7)), tags[0].Tagger?.When);
        Assert.Equal(new TagInfo("plain", "cccc", "cccc", null, null), tags[1]);
    }

    [Fact]
    public async Task Tags_left_pointing_at_a_tag_are_peeled_to_their_commit()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var commit = await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        await _environment.GitAsync(repository, "tag", "-a", "inner", "-m", "inner");
        await _environment.GitAsync(repository, "tag", "-a", "outer", "inner", "-m", "outer");
        var inner = await _environment.GitAsync(repository, "rev-parse", "inner");
        var outer = await _environment.GitAsync(repository, "rev-parse", "outer");
        var layout = await LayoutAsync(repository);
        // What git before the full-peel change reports: the outer tag's peeled object is still the inner tag.
        var tags = new List<TagInfo> { new("plain", commit, commit, null, null), new("outer", outer, inner, "outer", null) };

        await GitListing.PeelAsync(_environment.Runner, layout, tags, [1], CancellationToken.None);

        Assert.Equal(commit, tags[1].CommitSha);
        Assert.Equal(commit, tags[0].CommitSha);
    }

    [Fact]
    public async Task Stashes_are_listed_newest_first()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "one");
        await _environment.GitAsync(repository, "stash", "push", "-q", "-m", "first stash");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "two");
        await _environment.GitAsync(repository, "stash", "push", "-q");
        await _environment.GitAsync(repository, "config", "log.showSignature", "true");
        var layout = await LayoutAsync(repository);

        var stashes = await GitListing.StashesAsync(_environment.Runner, layout);

        Assert.Equal(new[] { 0, 1 }, stashes.Select(stash => stash.Index));
        Assert.Equal(await _environment.GitAsync(repository, "rev-parse", "stash@{0}"), stashes[0].Sha);
        Assert.Equal(await _environment.GitAsync(repository, "rev-parse", "stash@{1}"), stashes[1].Sha);
        Assert.StartsWith("WIP on main: ", stashes[0].Message);
        Assert.Equal("On main: first stash", stashes[1].Message);
        Assert.True(stashes[0].When > DateTimeOffset.Now.AddMinutes(-10));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.TagListingTests`
Expected: build fails with CS0117 (`GitListing` does not contain a definition for `TagsAsync`) and CS0246 (`TagInfo` could not be found).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Listing/TagListing.cs`:

```csharp
using System.Globalization;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Git.Listing;

public sealed record TagInfo(string Name, string Sha, string CommitSha, string? Message, GitSignature? Tagger);

public sealed record StashInfo(int Index, string Sha, string Message, DateTimeOffset When);

public static partial class GitListing
{
    private const int TagFieldCount = 10;

    // Every field ends with NUL, so a multi-line tag message cannot be confused with the next record.
    private const string TagFormat =
        "--format=%(refname)%00%(objectname)%00%(objecttype)%00%(*objectname)%00%(*objecttype)%00"
        + "%(taggername)%00%(taggeremail)%00%(taggerdate:iso-strict)%00%(contents:subject)%00%(contents:body)%00";

    private const string TagPrefix = "refs/tags/";

    public static async Task<IReadOnlyList<TagInfo>> TagsAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var output = await ReadTextAsync(runner, layout, ["for-each-ref", TagFormat, "refs/tags"], cancellationToken)
            .ConfigureAwait(false);
        var tags = ParseTags(output, out var unpeeled);
        await PeelAsync(runner, layout, tags, unpeeled, cancellationToken).ConfigureAwait(false);
        return tags;
    }

    // Older git peels %(*objectname) only one level, so a tag of a tag still names a tag: peel those fully.
    internal static async Task PeelAsync(
        GitRunner runner,
        RepositoryLayout layout,
        List<TagInfo> tags,
        IReadOnlyList<int> unpeeled,
        CancellationToken cancellationToken
    )
    {
        if (unpeeled.Count == 0)
            return;
        var peeled = await ReadTextAsync(
                runner,
                layout,
                ["rev-parse", .. unpeeled.Select(index => tags[index].Sha + "^{}")],
                cancellationToken
            )
            .ConfigureAwait(false);
        var shas = peeled.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < unpeeled.Count; i++)
            tags[unpeeled[i]] = tags[unpeeled[i]] with { CommitSha = shas[i] };
    }

    public static async Task<IReadOnlyList<StashInfo>> StashesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var output = await ReadTextAsync(
                runner,
                layout,
                ["stash", "list", "-z", "--no-show-signature", "--format=%gd%x00%H%x00%cI%x00%gs"],
                cancellationToken
            )
            .ConfigureAwait(false);
        return ParseStashes(output);
    }

    internal static List<TagInfo> ParseTags(string output, out List<int> unpeeled)
    {
        var tags = new List<TagInfo>();
        unpeeled = [];
        var fields = output.Split('\0');
        for (var start = 0; start + TagFieldCount <= fields.Length; start += TagFieldCount)
        {
            var refName = fields[start].TrimStart('\n');
            var sha = fields[start + 1];
            if (fields[start + 2] != "tag")
            {
                tags.Add(new TagInfo(ShortTagName(refName), sha, sha, null, null));
                continue;
            }

            var subject = fields[start + 8];
            var body = fields[start + 9].TrimEnd('\n');
            var message = body.Length == 0 ? subject : subject + "\n\n" + body;
            GitSignature? tagger =
                fields[start + 7].Length == 0
                    ? null
                    : new GitSignature(
                        fields[start + 5],
                        fields[start + 6].Trim('<', '>'),
                        DateTimeOffset.Parse(fields[start + 7], CultureInfo.InvariantCulture)
                    );
            if (fields[start + 4] == "tag")
                unpeeled.Add(tags.Count);
            tags.Add(new TagInfo(ShortTagName(refName), sha, fields[start + 3], message, tagger));
        }
        return tags;
    }

    // "stash list -z" separates records with NUL as well, so every four fields make one stash.
    internal static IReadOnlyList<StashInfo> ParseStashes(string output)
    {
        var stashes = new List<StashInfo>();
        var fields = output.Split('\0');
        for (var start = 0; start + 4 <= fields.Length; start += 4)
        {
            var selector = fields[start];
            var open = selector.IndexOf('{');
            var close = selector.IndexOf('}');
            if (
                open < 0
                || close < open
                || !int.TryParse(
                    selector.AsSpan(open + 1, close - open - 1),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var index
                )
            )
                throw new FormatException($"Unexpected stash selector: {selector}");
            stashes.Add(
                new StashInfo(
                    index,
                    fields[start + 1],
                    fields[start + 3],
                    DateTimeOffset.Parse(fields[start + 2], CultureInfo.InvariantCulture)
                )
            );
        }
        return stashes;
    }

    private static string ShortTagName(string refName) =>
        refName.StartsWith(TagPrefix, StringComparison.Ordinal) ? refName[TagPrefix.Length..] : refName;
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.TagListingTests`
Expected: PASS, 5 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Listing/TagListing.cs tests/Darkraise.Tests/Git/TagListingTests.cs
git add src/Darkraise/Git/Listing/TagListing.cs tests/Darkraise.Tests/Git/TagListingTests.cs
git commit -m "feat(git): list tags and stashes"
```

---

### Task 10: Submodule and worktree listings

**Files:**
- Create: `src/Darkraise/Git/Listing/StructureListing.cs`
- Test: `tests/Darkraise.Tests/Git/StructureListingTests.cs`

**Interfaces:**
- Consumes: `GitListing` part and its private `ReadTextAsync`, `ShortName`, `NormalizePath` (Task 8); F0's `GitRunner`, `GitInvocation`, `GitCommandException`, `RepositoryLayout`, `RepositoryLocator`, `GitTestEnvironment` (including `DeleteDirectory`)
- Produces: `SubmoduleState`, `SubmoduleInfo`, `WorktreeInfo`, `GitListing.SubmodulesAsync`, `GitListing.WorktreesAsync` (Contracts, Task 10)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

The conflicted-submodule test merges two branches that point the same gitlink at sibling commits; the merge exits non-zero by design, so it runs through `Runner.RunAsync` rather than `GitAsync`. The two submodule tests clone and run `git submodule status`, so they take several seconds each.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/StructureListingTests.cs`:

```csharp
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Listing;

namespace Darkraise.Tests.Git;

public sealed class StructureListingTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private static void AssertSamePath(string expected, string actual) =>
        Assert.Equal(Path.GetFullPath(expected), actual, ignoreCase: true);

    // super records two submodules, one with a space in its path; clone has neither initialized.
    private async Task<(string Library, string Clone)> BuildSubmodulesAsync()
    {
        var library = await _environment.InitRepositoryAsync("library");
        await _environment.CommitFileAsync(library, "lib.txt", "lib", "library");
        var other = await _environment.InitRepositoryAsync("other");
        await _environment.CommitFileAsync(other, "other.txt", "other", "other");
        var super = await _environment.InitRepositoryAsync("super");
        await _environment.CommitFileAsync(super, "app.txt", "app", "app");
        await _environment.GitAsync(super, "submodule", "add", "-q", library, "sub one");
        await _environment.GitAsync(super, "submodule", "add", "-q", "--name", "other.name", other, "libs/other");
        await _environment.GitAsync(super, "commit", "-q", "-m", "submodules");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", super, clone);
        return (library, clone);
    }

    [Fact]
    public async Task Submodules_report_their_initialization_state()
    {
        var (library, clone) = await BuildSubmodulesAsync();
        var recorded = await _environment.GitAsync(clone, "rev-parse", "HEAD:sub one");

        var fresh = await GitListing.SubmodulesAsync(_environment.Runner, await LayoutAsync(clone));
        await _environment.GitAsync(clone, "submodule", "update", "-q", "--init", "--", "sub one");
        var current = await GitListing.SubmodulesAsync(_environment.Runner, await LayoutAsync(clone));
        var moved = await _environment.CommitFileAsync(Path.Combine(clone, "sub one"), "new.txt", "new", "inside");
        var modified = await GitListing.SubmodulesAsync(_environment.Runner, await LayoutAsync(clone));

        Assert.Equal(new[] { "libs/other", "sub one" }, fresh.Select(submodule => submodule.Path));
        Assert.Equal(new[] { "other.name", "sub one" }, fresh.Select(submodule => submodule.Name));
        Assert.Equal(library, fresh[1].Url);
        Assert.All(fresh, submodule => Assert.Equal(SubmoduleState.NotInitialized, submodule.State));
        Assert.Equal(recorded, fresh[1].Sha);
        Assert.Equal((SubmoduleState.Current, recorded), (current[1].State, current[1].Sha));
        Assert.Equal(SubmoduleState.NotInitialized, current[0].State);
        Assert.Equal((SubmoduleState.Modified, moved), (modified[1].State, modified[1].Sha));
    }

    [Fact]
    public async Task A_conflicting_submodule_update_is_reported()
    {
        var library = await _environment.InitRepositoryAsync("library");
        await _environment.CommitFileAsync(library, "lib.txt", "base", "base");
        var super = await _environment.InitRepositoryAsync("super");
        await _environment.CommitFileAsync(super, "app.txt", "app", "app");
        await _environment.GitAsync(super, "submodule", "add", "-q", library, "mod");
        await _environment.GitAsync(super, "commit", "-q", "-m", "submodule");
        await _environment.GitAsync(library, "branch", "y");
        var x = await _environment.CommitFileAsync(library, "lib.txt", "x", "x");
        await _environment.GitAsync(library, "checkout", "-q", "y");
        var y = await _environment.CommitFileAsync(library, "lib.txt", "y", "y");
        await _environment.GitAsync(super, "branch", "other");
        await _environment.GitAsync(super, "update-index", "--cacheinfo", $"160000,{x},mod");
        await _environment.GitAsync(super, "commit", "-q", "-m", "to x");
        await _environment.GitAsync(super, "checkout", "-q", "other");
        await _environment.GitAsync(super, "update-index", "--cacheinfo", $"160000,{y},mod");
        await _environment.GitAsync(super, "commit", "-q", "-m", "to y");
        var merge = await _environment.Runner.RunAsync(new GitInvocation(super, ["merge", "main"]) { IsRead = false });
        Assert.NotEqual(0, merge.ExitCode);

        var submodules = await GitListing.SubmodulesAsync(_environment.Runner, await LayoutAsync(super));

        Assert.Equal(SubmoduleState.Conflicted, Assert.Single(submodules).State);
    }

    [Fact]
    public async Task A_repository_without_submodules_and_a_bare_repository_list_none()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        var bare = await _environment.InitRepositoryAsync("bare.git", "--bare");

        Assert.Empty(await GitListing.SubmodulesAsync(_environment.Runner, await LayoutAsync(repository)));
        Assert.Empty(await GitListing.SubmodulesAsync(_environment.Runner, await LayoutAsync(bare)));
    }

    [Fact]
    public void Status_lines_match_declared_paths_that_contain_spaces()
    {
        var declared = GitListing.ParseGitmodules(
            "submodule.sub one.path\nsub one\0submodule.sub one.url\n../origin\0submodule.a.b.path\nsub\0"
        );

        var submodules = GitListing.ParseSubmoduleStatus(
            "+05f48407af3e35fc2b8921064cb0937d22b6b4bd sub one (heads/main-1-g05f4840)\n"
                + "-0b3429906e6116800da42b28109e9cdce7fbe31d sub\n"
                + "U0000000000000000000000000000000000000000 unknown\n",
            declared
        );

        Assert.Equal(new[] { ("sub one", "sub one", "../origin"), ("a.b", "sub", (string?)null) }, declared);
        Assert.Equal(
            new[]
            {
                new SubmoduleInfo(
                    "sub one",
                    "sub one",
                    "../origin",
                    "05f48407af3e35fc2b8921064cb0937d22b6b4bd",
                    SubmoduleState.Modified
                ),
                new SubmoduleInfo("sub", "a.b", null, "0b3429906e6116800da42b28109e9cdce7fbe31d", SubmoduleState.NotInitialized),
            },
            submodules
        );
    }

    [Fact]
    public async Task Worktrees_report_branches_detached_locked_and_prunable_entries()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var head = await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        var feature = Path.Combine(_environment.Root, "wt feature");
        var detached = Path.Combine(_environment.Root, "wt detached");
        var gone = Path.Combine(_environment.Root, "wt gone");
        await _environment.GitAsync(repository, "worktree", "add", "-q", "-b", "feature", feature);
        await _environment.GitAsync(repository, "worktree", "add", "-q", "--detach", detached);
        await _environment.GitAsync(repository, "worktree", "lock", "--reason", "on a usb drive", detached);
        await _environment.GitAsync(repository, "worktree", "add", "-q", "--detach", gone);
        GitTestEnvironment.DeleteDirectory(gone);

        var worktrees = await GitListing.WorktreesAsync(_environment.Runner, await LayoutAsync(feature));

        // The main worktree comes first; linked ones follow in the order of their admin directory names.
        Assert.Equal(4, worktrees.Count);
        AssertSamePath(repository, worktrees[0].Path);
        Assert.Equal(
            (head, "main", true, false, false),
            (worktrees[0].Head, worktrees[0].Branch, worktrees[0].IsMain, worktrees[0].IsDetached, worktrees[0].IsLocked)
        );
        WorktreeInfo At(string path) =>
            Assert.Single(
                worktrees,
                worktree => string.Equals(worktree.Path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)
            );
        Assert.Equal(("feature", false, head), (At(feature).Branch, At(feature).IsMain, At(feature).Head));
        Assert.Equal(
            ((string?)null, true, true, false),
            (At(detached).Branch, At(detached).IsDetached, At(detached).IsLocked, At(detached).IsPrunable)
        );
        Assert.True(At(gone).IsPrunable);
    }

    [Fact]
    public async Task A_bare_main_repository_is_listed_as_bare()
    {
        var bare = await _environment.InitRepositoryAsync("bare.git", "--bare");
        var seed = await _environment.InitRepositoryAsync("seed");
        await _environment.CommitFileAsync(seed, "a.txt", "a", "first");
        await _environment.GitAsync(seed, "push", "-q", bare, "main");
        var linked = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(bare, "worktree", "add", "-q", linked, "main");

        var worktrees = await GitListing.WorktreesAsync(_environment.Runner, await LayoutAsync(bare));

        Assert.Equal(2, worktrees.Count);
        Assert.Equal((true, true, (string?)null), (worktrees[0].IsMain, worktrees[0].IsBare, worktrees[0].Head));
        Assert.Equal(("main", false), (worktrees[1].Branch, worktrees[1].IsBare));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.StructureListingTests`
Expected: build fails with CS0117 (`GitListing` does not contain a definition for `SubmodulesAsync`) and CS0103 (`SubmoduleState` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Listing/StructureListing.cs`:

```csharp
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Listing;

public enum SubmoduleState
{
    Current,
    NotInitialized,
    Modified,
    Conflicted,
}

public sealed record SubmoduleInfo(string Path, string Name, string? Url, string Sha, SubmoduleState State);

public sealed record WorktreeInfo(
    string Path,
    string? Head,
    string? Branch,
    bool IsMain,
    bool IsBare,
    bool IsDetached,
    bool IsLocked,
    bool IsPrunable
);

public static partial class GitListing
{
    // Sha is what "git submodule status" prints: the checked-out commit when Modified, else the recorded one.
    public static async Task<IReadOnlyList<SubmoduleInfo>> SubmodulesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.WorkTree is null)
            return [];

        // Exit code 1 means .gitmodules is missing or names no submodule.
        var modules = await runner
            .RunAsync(
                new GitInvocation(
                    layout.CommandDirectory,
                    ["config", "-z", "--file", ".gitmodules", "--get-regexp", @"^submodule\..*\.(path|url)$"]
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (modules.ExitCode == 1)
            return [];
        if (!modules.Success)
            throw new GitCommandException(modules);
        var declared = ParseGitmodules(modules.OutputText);
        if (declared.Count == 0)
            return [];

        var status = await ReadTextAsync(runner, layout, ["submodule", "status"], cancellationToken).ConfigureAwait(false);
        return ParseSubmoduleStatus(status, declared);
    }

    public static async Task<IReadOnlyList<WorktreeInfo>> WorktreesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var output = await ReadTextAsync(runner, layout, ["worktree", "list", "--porcelain", "-z"], cancellationToken)
            .ConfigureAwait(false);
        return ParseWorktrees(output);
    }

    // "config -z --get-regexp" prints "<key>\n<value>\0"; the subsection between "submodule." and the last
    // dot is the submodule name, which may itself contain dots or spaces.
    internal static IReadOnlyList<(string Name, string Path, string? Url)> ParseGitmodules(string output)
    {
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        var urls = new Dictionary<string, string>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var entry in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var newline = entry.IndexOf('\n');
            var key = newline < 0 ? entry : entry[..newline];
            var value = newline < 0 ? "" : entry[(newline + 1)..];
            var dot = key.LastIndexOf('.');
            if (dot <= "submodule.".Length)
                continue;
            var name = key["submodule.".Length..dot];
            var field = key[(dot + 1)..];
            if (field == "path")
            {
                paths[name] = value;
                if (!order.Contains(name))
                    order.Add(name);
            }
            else if (field == "url")
                urls[name] = value;
        }
        return order.Select(name => (name, paths[name], urls.GetValueOrDefault(name))).ToArray();
    }

    // Each line is "<state><sha> <path>[ (<describe>)]"; the path may contain spaces, so it is matched against
    // the declared paths rather than split.
    internal static IReadOnlyList<SubmoduleInfo> ParseSubmoduleStatus(
        string output,
        IReadOnlyList<(string Name, string Path, string? Url)> declared
    )
    {
        var submodules = new List<SubmoduleInfo>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var space = line.IndexOf(' ', 1);
            if (line.Length < 2 || space < 0)
                throw new FormatException($"Unexpected submodule status line: {line}");
            var state = line[0] switch
            {
                ' ' => SubmoduleState.Current,
                '-' => SubmoduleState.NotInitialized,
                '+' => SubmoduleState.Modified,
                'U' => SubmoduleState.Conflicted,
                _ => throw new FormatException($"Unexpected submodule status line: {line}"),
            };
            var sha = line[1..space];
            var rest = line[(space + 1)..];

            (string Name, string Path, string? Url)? match = null;
            foreach (var candidate in declared)
            {
                if (
                    (rest == candidate.Path || rest.StartsWith(candidate.Path + " (", StringComparison.Ordinal))
                    && (match is null || candidate.Path.Length > match.Value.Path.Length)
                )
                    match = candidate;
            }
            if (match is { } found)
                submodules.Add(new SubmoduleInfo(found.Path, found.Name, found.Url, sha, state));
        }
        return submodules;
    }

    // Records are NUL-separated attribute lines ("worktree <path>", "HEAD <sha>", "branch <ref>", "bare",
    // "detached", "locked [reason]", "prunable [reason]") and end with an empty field; the main worktree is first.
    internal static IReadOnlyList<WorktreeInfo> ParseWorktrees(string output)
    {
        var worktrees = new List<WorktreeInfo>();
        WorktreeInfo? current = null;
        foreach (var field in output.Split('\0'))
        {
            if (field.Length == 0)
            {
                if (current is not null)
                    worktrees.Add(current);
                current = null;
                continue;
            }

            var space = field.IndexOf(' ');
            var key = space < 0 ? field : field[..space];
            var value = space < 0 ? "" : field[(space + 1)..];
            if (key == "worktree")
            {
                if (current is not null)
                    worktrees.Add(current);
                current = new WorktreeInfo(NormalizePath(value), null, null, worktrees.Count == 0, false, false, false, false);
                continue;
            }
            if (current is null)
                continue;

            current = key switch
            {
                "HEAD" => current with { Head = value.Trim('0').Length == 0 ? null : value },
                "branch" => current with { Branch = ShortName(value) },
                "bare" => current with { IsBare = true },
                "detached" => current with { IsDetached = true },
                "locked" => current with { IsLocked = true },
                "prunable" => current with { IsPrunable = true },
                _ => current,
            };
        }
        if (current is not null)
            worktrees.Add(current);
        return worktrees;
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.StructureListingTests`
Expected: PASS, 6 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Listing/StructureListing.cs tests/Darkraise.Tests/Git/StructureListingTests.cs
git add src/Darkraise/Git/Listing/StructureListing.cs tests/Darkraise.Tests/Git/StructureListingTests.cs
git commit -m "feat(git): list submodules and worktrees"
```

---

### Task 11: Operation state reader

**Files:**
- Create: `src/Darkraise/Git/State/OperationStateReader.cs`
- Test: `tests/Darkraise.Tests/Git/OperationStateReaderTests.cs`

**Interfaces:**
- Consumes: F0's `RepositoryLayout`, `RepositoryLocator`, `GitInvocation`, `GitTestEnvironment`
- Produces: `OperationKind`, `OperationState`, `OperationStateReader` (Contracts, Task 11)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

Every state is produced by real git commands that stop on a conflict (rebase with both backends, merge, a cherry-pick sequence, revert, bisect, `git am`, and a rebase inside a linked worktree). The suite takes about 40 seconds.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/OperationStateReaderTests.cs`:

```csharp
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

public sealed class OperationStateReaderTests : IDisposable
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

    // main: base - main 1 - main 2 - main 3 (each rewrites f.txt);
    // topic: base - topic 1..3 (new files) - topic 4 (rewrites f.txt, conflicts) - topic 5.
    private async Task<(string Repository, Dictionary<string, string> Commits)> BuildDivergedAsync(string name = "repo")
    {
        var repository = await _environment.InitRepositoryAsync(name);
        var commits = new Dictionary<string, string>
        {
            ["base"] = await _environment.CommitFileAsync(repository, "f.txt", "base\n", "base"),
        };
        await _environment.GitAsync(repository, "branch", "topic");
        for (var i = 1; i <= 3; i++)
            commits[$"main {i}"] = await _environment.CommitFileAsync(repository, "f.txt", $"main {i}\n", $"main {i}");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        for (var i = 1; i <= 3; i++)
            commits[$"topic {i}"] = await _environment.CommitFileAsync(repository, $"t{i}.txt", $"topic {i}\n", $"topic {i}");
        commits["topic 4"] = await _environment.CommitFileAsync(repository, "f.txt", "topic conflict\n", "topic 4 conflicts");
        commits["topic 5"] = await _environment.CommitFileAsync(repository, "t5.txt", "after\n", "topic 5");
        return (repository, commits);
    }

    [Fact]
    public async Task A_clean_repository_has_no_operation()
    {
        var (repository, _) = await BuildDivergedAsync();

        Assert.Equal(
            new OperationState(OperationKind.None, null, null, null, null, null),
            OperationStateReader.Read(await LayoutAsync(repository))
        );
    }

    [Fact]
    public async Task A_stopped_rebase_reports_its_step_onto_and_branch()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await ExpectStopAsync(repository, "rebase", "main");

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal(new OperationState(OperationKind.Rebase, 4, 5, commits["topic 4"], commits["main 3"], "topic"), state);
    }

    [Fact]
    public async Task An_apply_backend_rebase_reports_its_step()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await ExpectStopAsync(repository, "rebase", "--apply", "main");

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal(new OperationState(OperationKind.Rebase, 4, 5, commits["topic 4"], commits["main 3"], "topic"), state);
    }

    [Fact]
    public async Task A_detached_rebase_has_no_branch_name()
    {
        var (repository, _) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "--detach", "topic");
        await ExpectStopAsync(repository, "rebase", "main");

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal((OperationKind.Rebase, (string?)null), (state.Kind, state.HeadName));
    }

    [Fact]
    public async Task A_merge_conflict_reports_the_merged_commit()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, "merge", "topic");

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal(new OperationState(OperationKind.Merge, null, null, commits["topic 5"], null, null), state);
    }

    [Fact]
    public async Task A_stopped_cherry_pick_sequence_reports_the_commit_being_applied()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, "cherry-pick", commits["topic 1"], commits["topic 4"], commits["topic 5"]);

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal(new OperationState(OperationKind.CherryPick, null, null, commits["topic 4"], null, null), state);
    }

    [Fact]
    public async Task A_cherry_pick_sequence_without_its_head_file_is_still_in_progress()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, "cherry-pick", commits["topic 4"], commits["topic 5"]);
        await File.WriteAllTextAsync(Path.Combine(repository, "f.txt"), "resolved\n");
        await _environment.GitAsync(repository, "add", "f.txt");
        await _environment.GitAsync(repository, "commit", "-q", "--no-edit");

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.True(Directory.Exists(Path.Combine(repository, ".git", "sequencer")));
        Assert.Equal(new OperationState(OperationKind.CherryPick, null, null, null, null, null), state);
    }

    [Fact]
    public async Task A_revert_conflict_reports_the_reverted_commit()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, "revert", "--no-edit", commits["main 2"]);

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal(new OperationState(OperationKind.Revert, null, null, commits["main 2"], null, null), state);
    }

    [Fact]
    public async Task A_bisect_session_is_reported_with_its_starting_branch()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "bisect", "start");
        await _environment.GitAsync(repository, "bisect", "bad");
        await _environment.GitAsync(repository, "bisect", "good", commits["base"]);

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal(new OperationState(OperationKind.Bisect, null, null, null, null, "main"), state);
    }

    [Fact]
    public async Task A_bisect_started_from_a_detached_head_has_no_branch_name()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "--detach", "main");
        await _environment.GitAsync(repository, "bisect", "start");
        await _environment.GitAsync(repository, "bisect", "bad");
        await _environment.GitAsync(repository, "bisect", "good", commits["base"]);

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal(new OperationState(OperationKind.Bisect, null, null, null, null, null), state);
    }

    [Fact]
    public async Task A_git_am_session_is_not_a_rebase()
    {
        var (repository, commits) = await BuildDivergedAsync();
        var patches = _environment.CreateDirectory("patches");
        await _environment.GitAsync(repository, "format-patch", "-q", "-1", commits["topic 4"], "-o", patches);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, ["am", .. Directory.GetFiles(patches)]);

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.True(File.Exists(Path.Combine(repository, ".git", "rebase-apply", "applying")));
        Assert.Equal(OperationKind.None, state.Kind);
    }

    [Fact]
    public async Task Each_worktree_reports_only_its_own_operation()
    {
        var (repository, _) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        var linked = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(repository, "worktree", "add", "-q", linked, "topic");
        await ExpectStopAsync(linked, "rebase", "main");

        var inLinked = OperationStateReader.Read(await LayoutAsync(linked));
        var inMain = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal((OperationKind.Rebase, 4, 5), (inLinked.Kind, inLinked.Step, inLinked.Total));
        Assert.Equal(OperationKind.None, inMain.Kind);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.OperationStateReaderTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.State` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/State/OperationStateReader.cs`:

```csharp
using System.Globalization;
using Darkraise.Git.Layout;

namespace Darkraise.Git.State;

public enum OperationKind
{
    None,
    Merge,
    Rebase,
    CherryPick,
    Revert,
    Bisect,
}

public sealed record OperationState(OperationKind Kind, int? Step, int? Total, string? StoppedAt, string? Onto, string? HeadName);

// Reads the marker files git leaves in the per-worktree git dir; no git process is started.
public static class OperationStateReader
{
    private static readonly OperationState Idle = new(OperationKind.None, null, null, null, null, null);

    public static OperationState Read(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var gitDir = layout.GitDir;
        var merge = Path.Combine(gitDir, "rebase-merge");
        if (Directory.Exists(merge))
        {
            return new OperationState(
                OperationKind.Rebase,
                ReadNumber(Path.Combine(merge, "msgnum")),
                ReadNumber(Path.Combine(merge, "end")),
                ReadLine(Path.Combine(merge, "stopped-sha")),
                ReadLine(Path.Combine(merge, "onto")),
                BranchName(ReadLine(Path.Combine(merge, "head-name")))
            );
        }

        // rebase-apply also holds "git am" sessions, which mark themselves with an "applying" file.
        var apply = Path.Combine(gitDir, "rebase-apply");
        if (Directory.Exists(apply) && !File.Exists(Path.Combine(apply, "applying")))
        {
            return new OperationState(
                OperationKind.Rebase,
                ReadNumber(Path.Combine(apply, "next")),
                ReadNumber(Path.Combine(apply, "last")),
                ReadLine(Path.Combine(apply, "original-commit")),
                ReadLine(Path.Combine(apply, "onto")),
                BranchName(ReadLine(Path.Combine(apply, "head-name")))
            );
        }

        if (ReadLine(Path.Combine(gitDir, "MERGE_HEAD")) is { } mergeHead)
            return Idle with { Kind = OperationKind.Merge, StoppedAt = mergeHead };
        if (ReadLine(Path.Combine(gitDir, "CHERRY_PICK_HEAD")) is { } pick)
            return Idle with { Kind = OperationKind.CherryPick, StoppedAt = pick };
        if (ReadLine(Path.Combine(gitDir, "REVERT_HEAD")) is { } revert)
            return Idle with { Kind = OperationKind.Revert, StoppedAt = revert };

        // A multi-commit cherry-pick or revert keeps its to-do list after a stop that left no *_HEAD file.
        var todo = ReadLine(Path.Combine(gitDir, "sequencer", "todo"));
        if (todo is not null && todo.StartsWith("pick ", StringComparison.Ordinal))
            return Idle with { Kind = OperationKind.CherryPick };
        if (todo is not null && todo.StartsWith("revert ", StringComparison.Ordinal))
            return Idle with { Kind = OperationKind.Revert };

        if (File.Exists(Path.Combine(gitDir, "BISECT_LOG")) || File.Exists(Path.Combine(gitDir, "BISECT_START")))
            return Idle with
            {
                Kind = OperationKind.Bisect,
                HeadName = BisectBranch(ReadLine(Path.Combine(gitDir, "BISECT_START"))),
            };

        return Idle;
    }

    // "refs/heads/topic" becomes "topic"; "detached HEAD" means no branch.
    private static string? BranchName(string? headName) =>
        headName switch
        {
            null or "detached HEAD" => null,
            _ when headName.StartsWith("refs/heads/", StringComparison.Ordinal) => headName["refs/heads/".Length..],
            _ => headName,
        };

    // BISECT_START holds the branch bisect started from, or the commit id when HEAD was detached.
    private static string? BisectBranch(string? start) =>
        start is { Length: 40 or 64 } && start.All(char.IsAsciiHexDigitLower) ? null : start;

    private static int? ReadNumber(string path) =>
        int.TryParse(ReadLine(path), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;

    // The first non-empty line, or null when the file is missing or empty. git may be rewriting the file.
    private static string? ReadLine(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                var trimmed = line.Trim();
                if (trimmed.Length > 0)
                    return trimmed;
            }
            return null;
        }
        catch (Exception exception)
            when (exception is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.OperationStateReaderTests`
Expected: PASS, 12 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/State/OperationStateReader.cs tests/Darkraise.Tests/Git/OperationStateReaderTests.cs
git add src/Darkraise/Git/State/OperationStateReader.cs tests/Darkraise.Tests/Git/OperationStateReaderTests.cs
git commit -m "feat(git): read merge, rebase and bisect state"
```

---

### Task 12: Repository scanner

**Files:**
- Create: `src/Darkraise/Git/Scanning/RepositoryScanner.cs`
- Test: `tests/Darkraise.Tests/Git/RepositoryScannerTests.cs`

**Interfaces:**
- Consumes: F0's `GitTestEnvironment`
- Produces: `RepositoryScanner` (Contracts, Task 12)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/RepositoryScannerTests.cs`:

```csharp
using Darkraise.Git.Scanning;

namespace Darkraise.Tests.Git;

public sealed class RepositoryScannerTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private static async Task<List<string>> ScanAsync(
        string root,
        int maxDepth = 4,
        CancellationToken cancellationToken = default
    )
    {
        var found = new List<string>();
        await foreach (var repository in RepositoryScanner.ScanAsync(root, maxDepth, cancellationToken))
            found.Add(repository);
        return found;
    }

    private string Relative(string path) =>
        Path.GetRelativePath(Path.Combine(_environment.Root, "scan"), path).Replace('\\', '/');

    private async Task<string> BuildTreeAsync()
    {
        var scan = _environment.CreateDirectory("scan");
        var alpha = await _environment.InitRepositoryAsync("scan/alpha");
        await _environment.CommitFileAsync(alpha, "a.txt", "a", "first");
        await _environment.InitRepositoryAsync("scan/alpha/nested");
        await _environment.GitAsync(alpha, "worktree", "add", "-q", Path.Combine(scan, "wt"));
        await _environment.InitRepositoryAsync("scan/group/beta");
        await _environment.InitRepositoryAsync("scan/group/deep/a/four");
        await _environment.InitRepositoryAsync("scan/group/deep/a/b/five");
        await _environment.InitRepositoryAsync("scan/node_modules/package");
        await _environment.InitRepositoryAsync("scan/tool/bin/output");
        await _environment.InitRepositoryAsync("scan/tool/obj/output");
        await _environment.InitRepositoryAsync("scan/.hidden/repo");
        var hidden = await _environment.InitRepositoryAsync("scan/attribute-hidden/repo");
        File.SetAttributes(Path.GetDirectoryName(hidden)!, FileAttributes.Directory | FileAttributes.Hidden);
        _environment.CreateDirectory("scan/plain/empty");
        _environment.CreateDirectory("scan/fake/.git");
        return scan;
    }

    [Fact]
    public async Task Work_trees_are_found_breadth_first_down_to_the_depth_limit()
    {
        var scan = await BuildTreeAsync();

        var found = await ScanAsync(scan);
        var deeper = await ScanAsync(scan, maxDepth: 5);

        Assert.Equal(new[] { "alpha", "wt", "group/beta", "group/deep/a/four" }, found.Select(Relative));
        Assert.Equal(new[] { "alpha", "wt", "group/beta", "group/deep/a/four", "group/deep/a/b/five" }, deeper.Select(Relative));
    }

    [Fact]
    public async Task A_root_that_is_a_repository_is_the_only_result()
    {
        var scan = await BuildTreeAsync();

        var found = await ScanAsync(Path.Combine(scan, "alpha") + Path.DirectorySeparatorChar);

        Assert.Equal(new[] { Path.Combine(scan, "alpha") }, found);
    }

    [Fact]
    public async Task A_missing_root_yields_nothing_and_depth_zero_checks_only_the_root()
    {
        var scan = await BuildTreeAsync();

        Assert.Empty(await ScanAsync(Path.Combine(scan, "missing")));
        Assert.Empty(await ScanAsync(scan, maxDepth: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ScanAsync(scan, maxDepth: -1));
    }

    [Fact]
    public async Task Cancellation_stops_the_scan()
    {
        var scan = await BuildTreeAsync();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ScanAsync(scan, cancellationToken: cancellation.Token));
    }

    public void Dispose()
    {
        var hidden = Path.Combine(_environment.Root, "scan", "attribute-hidden");
        if (Directory.Exists(hidden))
            File.SetAttributes(hidden, FileAttributes.Directory);
        _environment.Dispose();
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.RepositoryScannerTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Scanning` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Scanning/RepositoryScanner.cs`:

```csharp
using System.Runtime.CompilerServices;

namespace Darkraise.Git.Scanning;

public static class RepositoryScanner
{
    private static readonly HashSet<string> SkippedNames = new(StringComparer.OrdinalIgnoreCase) { "node_modules", "bin", "obj" };

    // Breadth-first, so shallower repositories come first. A repository's own folders are not searched, so
    // its submodules and nested clones are not reported separately. Junctions and symbolic links are skipped.
    public static async IAsyncEnumerable<string> ScanAsync(
        string root,
        int maxDepth = 4,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentOutOfRangeException.ThrowIfNegative(maxDepth);

        var start = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Directory.Exists(start))
            yield break;

        var queue = new Queue<(string Path, int Depth)>();
        queue.Enqueue((start, 0));
        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (directory, depth) = queue.Dequeue();
            var (isRepository, children) = await Task.Run(() => Inspect(directory, depth < maxDepth), cancellationToken)
                .ConfigureAwait(false);
            if (isRepository)
            {
                yield return directory;
                continue;
            }
            foreach (var child in children)
                queue.Enqueue((child, depth + 1));
        }
    }

    private static (bool IsRepository, IReadOnlyList<string> Children) Inspect(string directory, bool listChildren)
    {
        if (IsWorkTreeRoot(directory))
            return (true, []);
        if (!listChildren)
            return (false, []);

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System,
        };
        try
        {
            var children = Directory
                .EnumerateDirectories(directory, "*", options)
                .Where(child =>
                {
                    var name = Path.GetFileName(child);
                    return !name.StartsWith('.') && !SkippedNames.Contains(name);
                })
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return (false, children);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (false, []);
        }
    }

    // A work tree has a .git directory with a HEAD file, or a .git file pointing elsewhere (linked worktrees, submodules).
    private static bool IsWorkTreeRoot(string directory)
    {
        var dotGit = Path.Combine(directory, ".git");
        if (Directory.Exists(dotGit))
            return File.Exists(Path.Combine(dotGit, "HEAD"));
        if (!File.Exists(dotGit))
            return false;
        try
        {
            using var reader = new StreamReader(dotGit);
            return reader.ReadLine()?.StartsWith("gitdir:", StringComparison.Ordinal) == true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.RepositoryScannerTests`
Expected: PASS, 4 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Scanning/RepositoryScanner.cs tests/Darkraise.Tests/Git/RepositoryScannerTests.cs
git add src/Darkraise/Git/Scanning/RepositoryScanner.cs tests/Darkraise.Tests/Git/RepositoryScannerTests.cs
git commit -m "feat(git): scan folders for repositories"
```

---

### Task 13: Change kinds and path classification

**Files:**
- Create: `src/Darkraise/Git/Watching/RepositoryChange.cs`
- Create: `src/Darkraise/Git/Watching/RepositoryChangeClassifier.cs`
- Test: `tests/Darkraise.Tests/Git/RepositoryChangeClassifierTests.cs`

**Interfaces:**
- Consumes: F0's `RepositoryLayout`, `ObjectFormat`, `RefStorage`
- Produces: `RepositoryChangeKind`, `RepositoryChangedEventArgs`, `RepositoryWatcherOptions`, `RepositoryChangeClassifier` (Contracts, Task 13)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

This is spec 6.1's watcher rule set as a pure function: which roots to watch (two for a linked worktree or a submodule), which paths to ignore (`*.lock` in git dirs, `fsmonitor--daemon`, `lfs/`, `objects/pack/tmp_*`, `.vs/`), how a path maps to a change kind, and which locations need polling.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/RepositoryChangeClassifierTests.cs`:

```csharp
using Darkraise.Git.Layout;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

public sealed class RepositoryChangeClassifierTests
{
    private static readonly RepositoryLayout Normal = new(
        @"C:\repo",
        @"C:\repo\.git",
        @"C:\repo\.git",
        IsBare: false,
        IsLinkedWorktree: false,
        IsSubmodule: false,
        ObjectFormat.Sha1,
        RefStorage.Files
    );

    private static readonly RepositoryLayout Linked = new(
        @"C:\wt",
        @"C:\repo\.git\worktrees\wt",
        @"C:\repo\.git",
        IsBare: false,
        IsLinkedWorktree: true,
        IsSubmodule: false,
        ObjectFormat.Sha1,
        RefStorage.Files
    );

    private static readonly RepositoryLayout Submodule = new(
        @"C:\super\mod",
        @"C:\super\.git\modules\mod",
        @"C:\super\.git\modules\mod",
        IsBare: false,
        IsLinkedWorktree: false,
        IsSubmodule: true,
        ObjectFormat.Sha1,
        RefStorage.Files
    );

    private static readonly RepositoryLayout Bare = new(
        null,
        @"C:\bare.git",
        @"C:\bare.git",
        IsBare: true,
        IsLinkedWorktree: false,
        IsSubmodule: false,
        ObjectFormat.Sha1,
        RefStorage.Files
    );

    [Theory]
    [InlineData(@"C:\repo\src\a.cs", RepositoryChangeKind.WorkingTree)]
    [InlineData(@"C:\repo\yarn.lock", RepositoryChangeKind.WorkingTree)]
    [InlineData(@"C:\repo\.vs\state.json", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\src\.vs\x", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\HEAD", RepositoryChangeKind.Head)]
    [InlineData(@"C:\repo\.git\HEAD.lock", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\index", RepositoryChangeKind.Index)]
    [InlineData(@"C:\repo\.git\index.lock", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\config", RepositoryChangeKind.Config)]
    [InlineData(@"C:\repo\.git\refs\heads\main", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\refs\heads\main.lock", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\packed-refs", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\logs\HEAD", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\FETCH_HEAD", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\MERGE_HEAD", RepositoryChangeKind.OperationState)]
    [InlineData(@"C:\repo\.git\rebase-merge\msgnum", RepositoryChangeKind.OperationState)]
    [InlineData(@"C:\repo\.git\sequencer\todo", RepositoryChangeKind.OperationState)]
    [InlineData(@"C:\repo\.git\BISECT_LOG", RepositoryChangeKind.OperationState)]
    [InlineData(@"C:\repo\.git\objects\pack\pack-1.pack", RepositoryChangeKind.Objects)]
    [InlineData(@"C:\repo\.git\objects\ab\cdef", RepositoryChangeKind.Objects)]
    [InlineData(@"C:\repo\.git\objects\pack\tmp_pack_1", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\lfs\objects\ab\cd", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\fsmonitor--daemon\cookies\1", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\modules\lib\HEAD", RepositoryChangeKind.WorkingTree)]
    [InlineData(@"C:\repo\.git\info\exclude", RepositoryChangeKind.WorkingTree)]
    [InlineData(@"C:\repo\.git\worktrees\other\HEAD", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\worktrees\other\locked", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\worktrees\other\gitdir", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\worktrees\other", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\worktrees\other\index", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\worktrees\other\logs\HEAD", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\COMMIT_EDITMSG", RepositoryChangeKind.None)]
    [InlineData(@"C:\elsewhere\file.txt", RepositoryChangeKind.None)]
    [InlineData("c:/repo/.git/head", RepositoryChangeKind.Head)]
    public void Paths_in_an_ordinary_repository_are_classified(string path, RepositoryChangeKind expected)
    {
        Assert.Equal(expected, RepositoryChangeClassifier.Classify(Normal, path));
    }

    [Theory]
    [InlineData(@"C:\wt\a.txt", RepositoryChangeKind.WorkingTree)]
    [InlineData(@"C:\wt\.git", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\worktrees\wt\HEAD", RepositoryChangeKind.Head)]
    [InlineData(@"C:\repo\.git\worktrees\wt\index", RepositoryChangeKind.Index)]
    [InlineData(@"C:\repo\.git\worktrees\wt\MERGE_HEAD", RepositoryChangeKind.OperationState)]
    [InlineData(@"C:\repo\.git\refs\heads\main", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\HEAD", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\index", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\MERGE_HEAD", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\config", RepositoryChangeKind.Config)]
    [InlineData(@"C:\repo\.git\objects\pack\pack-1.idx", RepositoryChangeKind.Objects)]
    [InlineData(@"C:\repo\.git\worktrees\other\HEAD", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\worktrees\other\locked", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\src\a.txt", RepositoryChangeKind.None)]
    public void Paths_seen_from_a_linked_worktree_are_classified(string path, RepositoryChangeKind expected)
    {
        Assert.Equal(expected, RepositoryChangeClassifier.Classify(Linked, path));
    }

    [Theory]
    [InlineData(@"C:\super\mod\x.txt", RepositoryChangeKind.WorkingTree)]
    [InlineData(@"C:\super\mod\.git", RepositoryChangeKind.None)]
    [InlineData(@"C:\super\.git\modules\mod\HEAD", RepositoryChangeKind.Head)]
    [InlineData(@"C:\super\.git\modules\mod\refs\heads\main", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\super\app.txt", RepositoryChangeKind.None)]
    public void Paths_of_a_submodule_are_classified(string path, RepositoryChangeKind expected)
    {
        Assert.Equal(expected, RepositoryChangeClassifier.Classify(Submodule, path));
    }

    [Fact]
    public void Watch_roots_cover_the_work_tree_and_any_git_dir_outside_it()
    {
        Assert.Equal(new[] { @"C:\repo" }, RepositoryChangeClassifier.WatchRoots(Normal));
        Assert.Equal(new[] { @"C:\wt", @"C:\repo\.git" }, RepositoryChangeClassifier.WatchRoots(Linked));
        Assert.Equal(new[] { @"C:\super\mod", @"C:\super\.git\modules\mod" }, RepositoryChangeClassifier.WatchRoots(Submodule));
        Assert.Equal(new[] { @"C:\bare.git" }, RepositoryChangeClassifier.WatchRoots(Bare));
    }

    [Theory]
    [InlineData(@"\\server\share\repo", true)]
    [InlineData(@"\\wsl$\Ubuntu\home\me\repo", true)]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\me\repo", true)]
    [InlineData(@"\\?\UNC\server\share\repo", true)]
    [InlineData(@"\\?\C:\repo", false)]
    [InlineData(@"C:\repo", false)]
    public void Network_paths_need_polling(string path, bool expected)
    {
        Assert.Equal(expected, RepositoryChangeClassifier.IsNetworkPath(path));
    }

    [Fact]
    public void A_mapped_network_drive_needs_polling_and_a_local_drive_does_not()
    {
        DriveType Fake(string root) => root.StartsWith('Z') ? DriveType.Network : DriveType.Fixed;

        Assert.True(RepositoryChangeClassifier.IsNetworkPath(@"Z:\repo", Fake));
        Assert.True(RepositoryChangeClassifier.IsNetworkPath(@"\\?\Z:\repo", Fake));
        Assert.False(RepositoryChangeClassifier.IsNetworkPath(@"C:\repo", Fake));
        Assert.False(RepositoryChangeClassifier.IsNetworkPath(@"C:\repo"));
    }

    [Fact]
    public void A_layout_with_any_network_root_needs_polling()
    {
        var onShare = Normal with
        {
            WorkTree = @"\\server\share\repo",
            GitDir = @"\\server\share\repo\.git",
            CommonDir = @"\\server\share\repo\.git",
        };

        Assert.True(RepositoryChangeClassifier.RequiresPolling(onShare));
        Assert.False(RepositoryChangeClassifier.RequiresPolling(Normal));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.RepositoryChangeClassifierTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Watching` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Watching/RepositoryChange.cs`:

```csharp
namespace Darkraise.Git.Watching;

[Flags]
public enum RepositoryChangeKind
{
    None = 0,
    Refs = 1,
    Head = 2,
    Index = 4,
    WorkingTree = 8,
    Config = 16,
    OperationState = 32,
    Objects = 64,
    Full = 128,
}

public sealed class RepositoryChangedEventArgs(RepositoryChangeKind kinds) : EventArgs
{
    public RepositoryChangeKind Kinds { get; } = kinds;
}

public sealed record RepositoryWatcherOptions
{
    public TimeSpan Debounce { get; init; } = TimeSpan.FromMilliseconds(300);

    public TimeSpan PollingInterval { get; init; } = TimeSpan.FromSeconds(5);
}
```

Create `src/Darkraise/Git/Watching/RepositoryChangeClassifier.cs`:

```csharp
using Darkraise.Git.Layout;

namespace Darkraise.Git.Watching;

// Maps a changed path to the repository state it invalidates (spec 6.1 watcher rules).
internal static class RepositoryChangeClassifier
{
    internal static RepositoryChangeKind Classify(RepositoryLayout layout, string fullPath)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(fullPath);

        var path = Normalize(fullPath);
        if (TryRelative(path, layout.GitDir, out var gitRelative))
            return ClassifyGitDir(gitRelative);
        if (TryRelative(path, layout.CommonDir, out var commonRelative))
            return ClassifyCommonDir(commonRelative);
        if (layout.WorkTree is { } workTree && TryRelative(path, workTree, out var workRelative))
            return ClassifyWorkTree(workRelative);
        return RepositoryChangeKind.None;
    }

    // The work tree, the git dir and the common dir, minus any that another one already contains: one root
    // for an ordinary repository, two for a linked worktree or a submodule (whose git dir lies elsewhere).
    internal static IReadOnlyList<string> WatchRoots(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var roots = new List<string>(3);
        foreach (var candidate in new[] { layout.WorkTree, layout.CommonDir, layout.GitDir })
        {
            if (candidate is null)
                continue;
            var root = Normalize(candidate);
            if (roots.Any(existing => TryRelative(root, existing, out _)))
                continue;
            roots.RemoveAll(existing => TryRelative(existing, root, out _));
            roots.Add(root);
        }
        return roots;
    }

    // FileSystemWatcher is unreliable on UNC shares, \\wsl$ and mapped network drives.
    internal static bool RequiresPolling(RepositoryLayout layout) => WatchRoots(layout).Any(root => IsNetworkPath(root));

    internal static bool IsNetworkPath(string path, Func<string, DriveType>? driveType = null)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return true;
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
            return IsNetworkPath(path[4..], driveType);
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
            return true;

        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root))
            return false;
        try
        {
            return (driveType ?? DriveTypeOf)(root) == DriveType.Network;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static DriveType DriveTypeOf(string root) => new DriveInfo(root).DriveType;

    private static RepositoryChangeKind ClassifyGitDir(string relative)
    {
        if (relative.Length == 0 || IsIgnoredInGitDir(relative))
            return RepositoryChangeKind.None;

        var slash = relative.IndexOf('/');
        var top = slash < 0 ? relative : relative[..slash];
        if (relative.Equals("HEAD", StringComparison.OrdinalIgnoreCase))
            return RepositoryChangeKind.Head;
        if (
            relative.Equals("index", StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith("sharedindex.", StringComparison.OrdinalIgnoreCase)
        )
            return RepositoryChangeKind.Index;
        if (
            relative.Equals("config", StringComparison.OrdinalIgnoreCase)
            || relative.Equals("config.worktree", StringComparison.OrdinalIgnoreCase)
        )
            return RepositoryChangeKind.Config;
        if (IsAny(relative, "packed-refs", "FETCH_HEAD", "ORIG_HEAD") || IsAny(top, "refs", "reftable", "logs"))
            return RepositoryChangeKind.Refs;
        if (
            IsAny(
                relative,
                "MERGE_HEAD",
                "MERGE_MSG",
                "MERGE_MODE",
                "CHERRY_PICK_HEAD",
                "REVERT_HEAD",
                "REBASE_HEAD",
                "AUTO_MERGE"
            )
            || IsAny(top, "rebase-merge", "rebase-apply", "sequencer")
            || relative.StartsWith("BISECT_", StringComparison.OrdinalIgnoreCase)
        )
            return RepositoryChangeKind.OperationState;
        if (top.Equals("objects", StringComparison.OrdinalIgnoreCase))
            return RepositoryChangeKind.Objects;
        if (
            top.Equals("modules", StringComparison.OrdinalIgnoreCase)
            || IsAny(relative, "info/exclude", "info/attributes", "info/sparse-checkout")
        )
            return RepositoryChangeKind.WorkingTree;

        // Adding, removing, moving, locking or switching another worktree changes the worktree list and which
        // branches are checked out elsewhere; both are refreshed with the refs.
        if (top.Equals("worktrees", StringComparison.OrdinalIgnoreCase))
        {
            var parts = relative.Split('/');
            return parts.Length == 2 || parts.Length == 3 && IsAny(parts[2], "HEAD", "locked", "gitdir")
                ? RepositoryChangeKind.Refs
                : RepositoryChangeKind.None;
        }
        return RepositoryChangeKind.None;
    }

    // Seen from a linked worktree, the common dir holds shared refs, config and objects; its HEAD, index and
    // operation files belong to the main worktree, whose HEAD only matters as a checked-out-branch marker.
    private static RepositoryChangeKind ClassifyCommonDir(string relative)
    {
        if (relative.Equals("HEAD", StringComparison.OrdinalIgnoreCase))
            return RepositoryChangeKind.Refs;
        var kind = ClassifyGitDir(relative);
        return
            kind
                is RepositoryChangeKind.Refs
                    or RepositoryChangeKind.Config
                    or RepositoryChangeKind.Objects
                    or RepositoryChangeKind.WorkingTree
            ? kind
            : RepositoryChangeKind.None;
    }

    private static RepositoryChangeKind ClassifyWorkTree(string relative)
    {
        if (relative.Length == 0)
            return RepositoryChangeKind.None;
        var segments = relative.Split('/');
        if (segments[0].Equals(".git", StringComparison.OrdinalIgnoreCase))
            return RepositoryChangeKind.None;
        foreach (var segment in segments)
        {
            if (segment.Equals(".vs", StringComparison.OrdinalIgnoreCase))
                return RepositoryChangeKind.None;
        }
        return RepositoryChangeKind.WorkingTree;
    }

    // *.lock files come and go around every git write; the final rename reports the real file.
    private static bool IsIgnoredInGitDir(string relative) =>
        relative.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)
        || relative.StartsWith("fsmonitor--daemon", StringComparison.OrdinalIgnoreCase)
        || relative.Equals("lfs", StringComparison.OrdinalIgnoreCase)
        || relative.StartsWith("lfs/", StringComparison.OrdinalIgnoreCase)
        || relative.StartsWith("objects/pack/tmp_", StringComparison.OrdinalIgnoreCase);

    private static bool IsAny(string value, params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (value.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(path.Replace('/', '\\'));

    private static bool TryRelative(string path, string root, out string relative)
    {
        root = Normalize(root);
        if (path.Equals(root, StringComparison.OrdinalIgnoreCase))
        {
            relative = "";
            return true;
        }
        if (path.Length > root.Length && path[root.Length] == '\\' && path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            relative = path[(root.Length + 1)..].Replace('\\', '/');
            return true;
        }
        relative = "";
        return false;
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.RepositoryChangeClassifierTests`
Expected: PASS, 63 tests (60 theory rows, 3 facts).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Watching/RepositoryChange.cs src/Darkraise/Git/Watching/RepositoryChangeClassifier.cs tests/Darkraise.Tests/Git/RepositoryChangeClassifierTests.cs
git add src/Darkraise/Git/Watching/RepositoryChange.cs src/Darkraise/Git/Watching/RepositoryChangeClassifier.cs tests/Darkraise.Tests/Git/RepositoryChangeClassifierTests.cs
git commit -m "feat(git): classify repository file changes"
```

---

### Task 14: Change debouncer and write suppression

**Files:**
- Create: `src/Darkraise/Git/Watching/ChangeDebouncer.cs`
- Test: `tests/Darkraise.Tests/Git/ChangeDebouncerTests.cs`

**Interfaces:**
- Consumes: `RepositoryChangeKind` (Task 13)
- Produces: `ChangeDebouncer` (Contracts, Task 14)

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 3 = 5

Risk 3 (concurrency): `Add`, `Suppress`, the timer callback and `Dispose` race. Pending state is guarded by a short-held lock that `Add` takes; a second lock is held for a whole report and by `Suppress` and `Dispose`, so neither returns while a report is running and no report starts after either has returned. A timer callback that fires before the latest change re-arms itself instead of reporting early. The tests use real timers with short intervals, plus a report handler that blocks to hold a report in flight.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/ChangeDebouncerTests.cs`:

```csharp
using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

public sealed class ChangeDebouncerTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(3);

    private sealed class Recorder : IDisposable
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public Recorder(TimeSpan debounce) =>
            Debouncer = new ChangeDebouncer(debounce, kinds => Reports.Add((kinds, _clock.Elapsed)));

        public ChangeDebouncer Debouncer { get; }

        public BlockingCollection<(RepositoryChangeKind Kinds, TimeSpan At)> Reports { get; } = [];

        public RepositoryChangeKind Next()
        {
            Assert.True(Reports.TryTake(out var report, Wait), "no change was reported");
            return report.Kinds;
        }

        public void AssertQuiet(TimeSpan period) =>
            Assert.False(Reports.TryTake(out var report, period), $"unexpected report {report.Kinds}");

        public void Dispose() => Debouncer.Dispose();
    }

    [Fact]
    public void A_burst_of_changes_is_reported_once_with_every_kind()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(100));

        for (var i = 0; i < 10; i++)
        {
            recorder.Debouncer.Add(RepositoryChangeKind.Refs);
            recorder.Debouncer.Add(RepositoryChangeKind.Head);
            recorder.Debouncer.Add(RepositoryChangeKind.Index);
            recorder.Debouncer.Add(RepositoryChangeKind.None);
        }

        Assert.Equal(RepositoryChangeKind.Refs | RepositoryChangeKind.Head | RepositoryChangeKind.Index, recorder.Next());
        recorder.AssertQuiet(TimeSpan.FromMilliseconds(400));
    }

    [Fact]
    public void Changes_separated_by_a_quiet_interval_are_reported_separately()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50));

        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        Assert.Equal(RepositoryChangeKind.Refs, recorder.Next());
        recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree);

        Assert.Equal(RepositoryChangeKind.WorkingTree, recorder.Next());
    }

    [Fact]
    public void A_stream_that_never_goes_quiet_is_still_reported()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50));
        var clock = Stopwatch.StartNew();

        while (clock.Elapsed < TimeSpan.FromMilliseconds(1500))
        {
            recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree);
            Thread.Sleep(20);
        }

        Assert.True(recorder.Reports.Count >= 1, "nothing was reported while changes kept arriving");
        Assert.True(
            recorder.Reports.First().At < TimeSpan.FromMilliseconds(1200),
            $"first report at {recorder.Reports.First().At}"
        );
    }

    [Fact]
    public void A_suppressed_write_reports_one_full_change_when_it_ends()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50));

        recorder.Debouncer.Add(RepositoryChangeKind.Head);
        var suppression = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        recorder.Debouncer.Add(RepositoryChangeKind.Index);
        recorder.AssertQuiet(TimeSpan.FromMilliseconds(300));
        suppression.Dispose();

        Assert.Equal(RepositoryChangeKind.Full, recorder.Next());
        recorder.AssertQuiet(TimeSpan.FromMilliseconds(300));
    }

    [Fact]
    public void Nested_suppressions_end_with_the_last_one_and_a_second_dispose_is_ignored()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50));

        var outer = recorder.Debouncer.Suppress();
        var inner = recorder.Debouncer.Suppress();
        inner.Dispose();
        inner.Dispose();
        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        recorder.AssertQuiet(TimeSpan.FromMilliseconds(300));
        outer.Dispose();

        Assert.Equal(RepositoryChangeKind.Full, recorder.Next());
    }

    // A report handler that stops inside the report until released, to hold a report in flight.
    private sealed class BlockingReports : IDisposable
    {
        private readonly ManualResetEventSlim _entered = new();
        private readonly ManualResetEventSlim _release = new();

        public BlockingReports() =>
            Debouncer = new ChangeDebouncer(
                TimeSpan.FromMilliseconds(20),
                kinds =>
                {
                    Reports.Add(kinds);
                    if (Reports.Count == 1)
                    {
                        _entered.Set();
                        _release.Wait(Wait);
                    }
                }
            );

        public ChangeDebouncer Debouncer { get; }

        public BlockingCollection<RepositoryChangeKind> Reports { get; } = [];

        public void WaitUntilInsideReport() => Assert.True(_entered.Wait(Wait), "the report never started");

        public void Release() => _release.Set();

        public void Dispose()
        {
            _release.Set();
            Debouncer.Dispose();
        }
    }

    [Fact]
    public void Suppress_waits_for_a_report_in_flight_and_no_report_starts_after_it()
    {
        using var reports = new BlockingReports();
        reports.Debouncer.Add(RepositoryChangeKind.Refs);
        reports.WaitUntilInsideReport();

        var suppressing = Task.Run(reports.Debouncer.Suppress);
        Thread.Sleep(300);
        Assert.False(suppressing.IsCompleted, "Suppress returned while a report was still running");
        reports.Release();
        Assert.True(suppressing.Wait(Wait));
        reports.Debouncer.Add(RepositoryChangeKind.Head);
        Thread.Sleep(300);

        Assert.Equal(new[] { RepositoryChangeKind.Refs }, reports.Reports.ToArray());
        suppressing.Result.Dispose();
        Assert.True(SpinWait.SpinUntil(() => reports.Reports.Count == 2, Wait));
        Assert.Equal(RepositoryChangeKind.Full, reports.Reports.ToArray()[1]);
    }

    [Fact]
    public void Dispose_waits_for_a_report_in_flight_and_no_report_starts_after_it()
    {
        using var reports = new BlockingReports();
        reports.Debouncer.Add(RepositoryChangeKind.Refs);
        reports.WaitUntilInsideReport();

        var disposing = Task.Run(reports.Debouncer.Dispose);
        Thread.Sleep(300);
        Assert.False(disposing.IsCompleted, "Dispose returned while a report was still running");
        reports.Release();
        Assert.True(disposing.Wait(Wait));
        reports.Debouncer.Add(RepositoryChangeKind.Head);
        Thread.Sleep(300);

        Assert.Equal(new[] { RepositoryChangeKind.Refs }, reports.Reports.ToArray());
    }

    [Fact]
    public void Nothing_is_reported_after_dispose()
    {
        var recorder = new Recorder(TimeSpan.FromMilliseconds(50));
        var suppression = recorder.Debouncer.Suppress();

        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        recorder.Dispose();
        recorder.Debouncer.Add(RepositoryChangeKind.Head);
        suppression.Dispose();

        recorder.AssertQuiet(TimeSpan.FromMilliseconds(300));
        Assert.Throws<ObjectDisposedException>(() => recorder.Debouncer.Suppress());
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.ChangeDebouncerTests`
Expected: build fails with CS0246 (`ChangeDebouncer` could not be found).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Watching/ChangeDebouncer.cs`:

```csharp
using System.Diagnostics;

namespace Darkraise.Git.Watching;

// Collects change kinds and reports them once the stream has been quiet for the debounce interval, so a
// checkout's thousands of events become one refresh. A stream that never goes quiet (a build writing into
// the work tree) still reports at least every MaxDelayFactor debounce intervals.
//
// Two locks: _gate guards the pending state and is held only briefly, so Add never waits for a report;
// _dispatch is held for a whole report and by Suppress and Dispose, so neither returns while a report is
// running and no report starts after either has returned. A report handler therefore must not block on a
// thread that is calling Suppress or Dispose.
internal sealed class ChangeDebouncer : IDisposable
{
    internal const int MaxDelayFactor = 10;

    private readonly object _gate = new();
    private readonly object _dispatch = new();
    private readonly TimeSpan _debounce;
    private readonly TimeSpan _maxDelay;
    private readonly Action<RepositoryChangeKind> _report;
    private readonly Timer _timer;
    private RepositoryChangeKind _pending;
    private long _firstChange;
    private long _lastChange;
    private int _suppressions;
    private bool _disposed;

    public ChangeDebouncer(TimeSpan debounce, Action<RepositoryChangeKind> report)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(debounce, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(report);

        _debounce = debounce;
        _maxDelay = debounce * MaxDelayFactor;
        _report = report;
        _timer = new Timer(static state => ((ChangeDebouncer)state!).OnTimer(), this, Timeout.Infinite, Timeout.Infinite);
    }

    public void Add(RepositoryChangeKind kinds)
    {
        if (kinds == RepositoryChangeKind.None)
            return;
        lock (_gate)
        {
            if (_disposed || _suppressions > 0)
                return;
            Accumulate(kinds);
        }
    }

    // Changes are dropped until every suppression is disposed; then one Full change is reported.
    public IDisposable Suppress()
    {
        lock (_dispatch)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _suppressions++;
                _pending = RepositoryChangeKind.None;
                _timer.Change(Timeout.Infinite, Timeout.Infinite);
            }
        }
        return new Suppression(this);
    }

    public void Dispose()
    {
        lock (_dispatch)
        {
            lock (_gate)
            {
                if (_disposed)
                    return;
                _disposed = true;
                _pending = RepositoryChangeKind.None;
            }
        }
        _timer.Dispose();
    }

    private void EndSuppression()
    {
        lock (_gate)
        {
            _suppressions--;
            if (_disposed || _suppressions > 0)
                return;
            Accumulate(RepositoryChangeKind.Full);
        }
    }

    // Called under _gate.
    private void Accumulate(RepositoryChangeKind kinds)
    {
        var now = Stopwatch.GetTimestamp();
        if (_pending == RepositoryChangeKind.None)
            _firstChange = now;
        _lastChange = now;
        _pending |= kinds;
        _timer.Change(DueTime(now), Timeout.InfiniteTimeSpan);
    }

    // Called under _gate: whichever comes first, a quiet debounce interval or the maximum delay.
    private TimeSpan DueTime(long now)
    {
        var quiet = _debounce - Stopwatch.GetElapsedTime(_lastChange, now);
        var deadline = _maxDelay - Stopwatch.GetElapsedTime(_firstChange, now);
        var due = quiet < deadline ? quiet : deadline;
        return due > TimeSpan.Zero ? due : TimeSpan.Zero;
    }

    private void OnTimer()
    {
        lock (_dispatch)
        {
            RepositoryChangeKind kinds;
            lock (_gate)
            {
                if (_disposed || _suppressions > 0 || _pending == RepositoryChangeKind.None)
                    return;

                // A callback queued before the latest change may fire early; wait out the rest of the interval.
                var due = DueTime(Stopwatch.GetTimestamp());
                if (due > TimeSpan.Zero)
                {
                    _timer.Change(due, Timeout.InfiniteTimeSpan);
                    return;
                }
                kinds = _pending;
                _pending = RepositoryChangeKind.None;
            }
            _report(kinds);
        }
    }

    private sealed class Suppression(ChangeDebouncer owner) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                owner.EndSuppression();
        }
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.ChangeDebouncerTests`
Expected: PASS, 8 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Watching/ChangeDebouncer.cs tests/Darkraise.Tests/Git/ChangeDebouncerTests.cs
git add src/Darkraise/Git/Watching/ChangeDebouncer.cs tests/Darkraise.Tests/Git/ChangeDebouncerTests.cs
git commit -m "feat(git): debounce changes and suppress writes"
```

---

### Task 15: Git dir snapshot for polling

**Files:**
- Create: `src/Darkraise/Git/Watching/GitDirSnapshot.cs`
- Test: `tests/Darkraise.Tests/Git/GitDirSnapshotTests.cs`

**Interfaces:**
- Consumes: `RepositoryChangeKind` (Task 13); F0's `RepositoryLayout`, `RepositoryLocator`, `GitInvocation`, `GitTestEnvironment`
- Produces: `GitDirSnapshot` (Contracts, Task 15)

**Implementer:** dr-superpowers:impl-sonnet-low
**Executor:** codex gpt-6-sol / low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitDirSnapshotTests.cs`:

```csharp
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

public sealed class GitDirSnapshotTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private async Task<string> RepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        return repository;
    }

    // Runs a change and returns the kinds whose fingerprint moved.
    private static async Task<RepositoryChangeKind> ChangedByAsync(RepositoryLayout layout, Func<Task> change)
    {
        var before = GitDirSnapshot.Capture(layout);
        await change();
        return before.Compare(GitDirSnapshot.Capture(layout));
    }

    [Fact]
    public async Task Nothing_changes_between_two_captures_of_an_idle_repository()
    {
        var layout = await LayoutAsync(await RepositoryAsync());

        Assert.Equal(RepositoryChangeKind.None, await ChangedByAsync(layout, () => Task.CompletedTask));
    }

    [Fact]
    public async Task Each_kind_of_git_write_moves_its_fingerprint()
    {
        var repository = await RepositoryAsync();
        var layout = await LayoutAsync(repository);

        var branch = await ChangedByAsync(layout, () => _environment.GitAsync(repository, "branch", "feature"));
        var checkout = await ChangedByAsync(
            layout,
            () => _environment.GitAsync(repository, "symbolic-ref", "HEAD", "refs/heads/feature")
        );
        var config = await ChangedByAsync(layout, () => _environment.GitAsync(repository, "config", "user.name", "Someone"));
        var stage = await ChangedByAsync(
            layout,
            async () =>
            {
                await File.WriteAllTextAsync(Path.Combine(repository, "b.txt"), "b\n");
                await _environment.GitAsync(repository, "add", "b.txt");
            }
        );
        var repack = await ChangedByAsync(layout, () => _environment.GitAsync(repository, "repack", "-adq"));

        Assert.Equal(RepositoryChangeKind.Refs, branch);
        Assert.True(checkout.HasFlag(RepositoryChangeKind.Head), checkout.ToString());
        Assert.Equal(RepositoryChangeKind.Config, config);
        Assert.Equal(RepositoryChangeKind.Index, stage);
        Assert.True(repack.HasFlag(RepositoryChangeKind.Objects), repack.ToString());
    }

    [Fact]
    public async Task Reflog_only_and_worktree_administration_changes_move_the_refs()
    {
        var repository = await RepositoryAsync();
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "one\n");
        await _environment.GitAsync(repository, "stash", "push", "-q");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "two\n");
        await _environment.GitAsync(repository, "stash", "push", "-q");
        var linked = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(repository, "worktree", "add", "-q", "--detach", linked);
        var layout = await LayoutAsync(repository);

        var olderStash = await ChangedByAsync(
            layout,
            () => _environment.GitAsync(repository, "stash", "drop", "-q", "stash@{1}")
        );
        var tmpBranch = await ChangedByAsync(layout, () => _environment.GitAsync(repository, "branch", "tmp_feature"));
        var locked = await ChangedByAsync(layout, () => _environment.GitAsync(repository, "worktree", "lock", linked));

        Assert.Equal(RepositoryChangeKind.Refs, olderStash);
        Assert.Equal(RepositoryChangeKind.Refs, tmpBranch);
        Assert.Equal(RepositoryChangeKind.Refs, locked);
    }

    [Fact]
    public async Task A_conflicted_merge_moves_the_operation_state()
    {
        var repository = await RepositoryAsync();
        await _environment.GitAsync(repository, "branch", "topic");
        await _environment.CommitFileAsync(repository, "a.txt", "main\n", "main");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await _environment.CommitFileAsync(repository, "a.txt", "topic\n", "topic");
        var layout = await LayoutAsync(repository);

        var merge = await ChangedByAsync(
            layout,
            async () =>
            {
                var result = await _environment.Runner.RunAsync(
                    new GitInvocation(repository, ["merge", "main"]) { IsRead = false }
                );
                Assert.NotEqual(0, result.ExitCode);
            }
        );

        Assert.True(merge.HasFlag(RepositoryChangeKind.OperationState), merge.ToString());
    }

    [Fact]
    public async Task A_linked_worktree_sees_shared_refs_and_its_own_head()
    {
        var repository = await RepositoryAsync();
        var linked = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(repository, "worktree", "add", "-q", "-b", "side", linked);
        var layout = await LayoutAsync(linked);

        var sharedBranch = await ChangedByAsync(layout, () => _environment.GitAsync(repository, "branch", "from-main"));
        var ownHead = await ChangedByAsync(layout, () => _environment.GitAsync(linked, "checkout", "-q", "-b", "other"));

        Assert.Equal(RepositoryChangeKind.Refs, sharedBranch);
        Assert.True(ownHead.HasFlag(RepositoryChangeKind.Head), ownHead.ToString());
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitDirSnapshotTests`
Expected: build fails with CS0103 (`GitDirSnapshot` does not exist in the current context).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Watching/GitDirSnapshot.cs`:

```csharp
using Darkraise.Git.Layout;

namespace Darkraise.Git.Watching;

// Polling mode compares two snapshots of the files that carry repository state: one fingerprint per change
// kind, built from each file's path, length and last write time. The work tree is not fingerprinted.
internal sealed class GitDirSnapshot
{
    private static readonly RepositoryChangeKind[] Kinds =
    [
        RepositoryChangeKind.Head,
        RepositoryChangeKind.Index,
        RepositoryChangeKind.Config,
        RepositoryChangeKind.Refs,
        RepositoryChangeKind.OperationState,
        RepositoryChangeKind.Objects,
    ];

    private static readonly string[] OperationFiles =
    [
        "MERGE_HEAD",
        "CHERRY_PICK_HEAD",
        "REVERT_HEAD",
        "REBASE_HEAD",
        "BISECT_LOG",
        "BISECT_START",
        Path.Combine("rebase-merge", "msgnum"),
        Path.Combine("rebase-merge", "stopped-sha"),
        Path.Combine("rebase-apply", "next"),
        Path.Combine("sequencer", "todo"),
    ];

    private readonly Dictionary<RepositoryChangeKind, int> _fingerprints;

    private GitDirSnapshot(Dictionary<RepositoryChangeKind, int> fingerprints) => _fingerprints = fingerprints;

    public static GitDirSnapshot Capture(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var gitDir = layout.GitDir;
        var commonDir = layout.CommonDir;
        var fingerprints = new Dictionary<RepositoryChangeKind, int>
        {
            [RepositoryChangeKind.Head] = Fingerprint(Path.Combine(gitDir, "HEAD")),
            [RepositoryChangeKind.Index] = Fingerprint(Path.Combine(gitDir, "index")),
            [RepositoryChangeKind.Config] = Fingerprint(
                Path.Combine(commonDir, "config"),
                Path.Combine(gitDir, "config.worktree")
            ),
            [RepositoryChangeKind.OperationState] = Fingerprint(OperationFiles.Select(file => Path.Combine(gitDir, file))),
            // A pack being written is named tmp_* until it is complete, as in the watcher's ignore list.
            [RepositoryChangeKind.Objects] = Fingerprint(
                Files(Path.Combine(commonDir, "objects", "pack"), recursive: false)
                    .Where(file => !Path.GetFileName(file).StartsWith("tmp_", StringComparison.OrdinalIgnoreCase))
            ),
        };

        var refs = new List<string>
        {
            Path.Combine(commonDir, "packed-refs"),
            Path.Combine(gitDir, "FETCH_HEAD"),
            Path.Combine(gitDir, "ORIG_HEAD"),
            // Dropping an older stash and moving HEAD change only these reflogs.
            Path.Combine(commonDir, "logs", "refs", "stash"),
            Path.Combine(gitDir, "logs", "HEAD"),
        };
        refs.AddRange(Files(Path.Combine(commonDir, "refs"), recursive: true));
        refs.AddRange(Files(Path.Combine(commonDir, "reftable"), recursive: false));
        if (layout.IsLinkedWorktree)
        {
            refs.Add(Path.Combine(commonDir, "HEAD"));
            refs.AddRange(Files(Path.Combine(gitDir, "refs"), recursive: true));
        }
        // Adding, removing, moving, locking or switching a worktree, as the watcher classifies it.
        foreach (var worktree in Directories(Path.Combine(commonDir, "worktrees")))
            refs.AddRange([Path.Combine(worktree, "HEAD"), Path.Combine(worktree, "locked"), Path.Combine(worktree, "gitdir")]);
        fingerprints[RepositoryChangeKind.Refs] = Fingerprint(refs);

        return new GitDirSnapshot(fingerprints);
    }

    public RepositoryChangeKind Compare(GitDirSnapshot newer)
    {
        ArgumentNullException.ThrowIfNull(newer);

        var changed = RepositoryChangeKind.None;
        foreach (var kind in Kinds)
        {
            if (_fingerprints[kind] != newer._fingerprints[kind])
                changed |= kind;
        }
        return changed;
    }

    private static int Fingerprint(params string[] paths) => Fingerprint((IEnumerable<string>)paths);

    private static int Fingerprint(IEnumerable<string> paths)
    {
        var hash = new HashCode();
        foreach (var path in paths.Order(StringComparer.OrdinalIgnoreCase))
        {
            var info = new FileInfo(path);
            hash.Add(path, StringComparer.OrdinalIgnoreCase);
            if (!info.Exists)
                continue;
            hash.Add(info.Length);
            hash.Add(info.LastWriteTimeUtc.Ticks);
        }
        return hash.ToHashCode();
    }

    private static IEnumerable<string> Files(string directory, bool recursive)
    {
        try
        {
            // Lock files exist only while git is writing, as in the watcher's ignore list.
            return Directory.Exists(directory)
                ? Directory
                    .GetFiles(directory, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                    .Where(file => !file.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
                : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static IEnumerable<string> Directories(string directory)
    {
        try
        {
            return Directory.Exists(directory) ? Directory.GetDirectories(directory) : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitDirSnapshotTests`
Expected: PASS, 5 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Watching/GitDirSnapshot.cs tests/Darkraise.Tests/Git/GitDirSnapshotTests.cs
git add src/Darkraise/Git/Watching/GitDirSnapshot.cs tests/Darkraise.Tests/Git/GitDirSnapshotTests.cs
git commit -m "feat(git): fingerprint git dir state for polling"
```

---

### Task 16: Repository watcher

**Files:**
- Create: `src/Darkraise/Git/Watching/RepositoryWatcher.cs`
- Test: `tests/Darkraise.Tests/Git/RepositoryWatcherTests.cs`

**Interfaces:**
- Consumes: `RepositoryChangeKind`, `RepositoryChangedEventArgs`, `RepositoryWatcherOptions`, `RepositoryChangeClassifier` (Task 13); `ChangeDebouncer` (Task 14); `GitDirSnapshot` (Task 15); F0's `RepositoryLayout`, `RepositoryLocator`, `GitTestEnvironment`
- Produces: `RepositoryWatcher` (Contracts, Task 16)

**Implementer:** dr-superpowers:impl-opus-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 3 = 6

Risk 3 (concurrency): `FileSystemWatcher` callbacks, the polling timer, `Start` and `Dispose` race; the watcher locks its own state, starts all roots or none (so a failed `Start` can be retried), calls each `Changed` handler separately, and leaves debouncing and suppression to `ChangeDebouncer`. The tests drive real `FileSystemWatcher` instances on temporary repositories and wait with timeouts of a few seconds.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/RepositoryWatcherTests.cs`:

```csharp
using System.Diagnostics;
using System.Threading.Channels;
using Darkraise.Git.Layout;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

public sealed class RepositoryWatcherTests : IDisposable
{
    private static readonly RepositoryWatcherOptions Fast = new() { Debounce = TimeSpan.FromMilliseconds(150) };

    private readonly GitTestEnvironment _environment = new();
    private readonly List<RepositoryWatcher> _watchers = [];

    private sealed class Events
    {
        private readonly Channel<RepositoryChangeKind> _channel = Channel.CreateUnbounded<RepositoryChangeKind>();

        public Events(RepositoryWatcher watcher) => watcher.Changed += (_, e) => _channel.Writer.TryWrite(e.Kinds);

        public int Count { get; private set; }

        // Ors reported kinds together until the condition holds or the time runs out.
        public async Task<RepositoryChangeKind> WaitForAsync(RepositoryChangeKind expected, TimeSpan? timeout = null)
        {
            var seen = RepositoryChangeKind.None;
            using var cancellation = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(5));
            try
            {
                while ((seen & expected) != expected)
                {
                    seen |= await _channel.Reader.ReadAsync(cancellation.Token);
                    Count++;
                }
            }
            catch (OperationCanceledException) { }
            return seen;
        }

        public async Task<RepositoryChangeKind> CollectAsync(TimeSpan period)
        {
            var seen = RepositoryChangeKind.None;
            using var cancellation = new CancellationTokenSource(period);
            try
            {
                while (true)
                {
                    seen |= await _channel.Reader.ReadAsync(cancellation.Token);
                    Count++;
                }
            }
            catch (OperationCanceledException) { }
            return seen;
        }
    }

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private async Task<string> RepositoryAsync(string name = "repo")
    {
        var repository = await _environment.InitRepositoryAsync(name);
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        return repository;
    }

    private (RepositoryWatcher Watcher, Events Events) Start(
        RepositoryLayout layout,
        RepositoryWatcherOptions? options = null,
        bool forcePolling = false
    )
    {
        var watcher = new RepositoryWatcher(layout, options ?? Fast, forcePolling);
        _watchers.Add(watcher);
        var events = new Events(watcher);
        watcher.Start();
        return (watcher, events);
    }

    [Fact]
    public async Task A_work_tree_edit_is_reported_as_a_working_tree_change_only()
    {
        var repository = await RepositoryAsync();
        var (_, events) = Start(await LayoutAsync(repository));

        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "edited\n");

        Assert.Equal(RepositoryChangeKind.WorkingTree, await events.WaitForAsync(RepositoryChangeKind.WorkingTree));
        Assert.Equal(RepositoryChangeKind.None, await events.CollectAsync(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task Git_writes_are_classified_by_what_they_touch()
    {
        var repository = await RepositoryAsync();
        var (_, events) = Start(await LayoutAsync(repository));

        await _environment.GitAsync(repository, "branch", "feature");
        var branch = await events.WaitForAsync(RepositoryChangeKind.Refs);
        branch |= await events.CollectAsync(TimeSpan.FromMilliseconds(600));
        await _environment.GitAsync(repository, "config", "user.name", "Someone");
        var config = await events.WaitForAsync(RepositoryChangeKind.Config);
        await _environment.GitAsync(repository, "symbolic-ref", "HEAD", "refs/heads/feature");
        var head = await events.WaitForAsync(RepositoryChangeKind.Head);

        Assert.Equal(RepositoryChangeKind.Refs, branch);
        Assert.Equal(RepositoryChangeKind.Config, config);
        Assert.True(head.HasFlag(RepositoryChangeKind.Head), head.ToString());
    }

    [Fact]
    public async Task Lock_files_and_visual_studio_state_are_ignored()
    {
        var repository = await RepositoryAsync();
        var (_, events) = Start(await LayoutAsync(repository));

        var lockFile = Path.Combine(repository, ".git", "refs", "heads", "feature.lock");
        await File.WriteAllTextAsync(lockFile, "");
        File.Delete(lockFile);
        Directory.CreateDirectory(Path.Combine(repository, ".vs"));
        await File.WriteAllTextAsync(Path.Combine(repository, ".vs", "state.json"), "{}");

        Assert.Equal(RepositoryChangeKind.None, await events.CollectAsync(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task A_flood_of_changes_becomes_one_event()
    {
        var repository = await RepositoryAsync();
        var (_, events) = Start(
            await LayoutAsync(repository),
            new RepositoryWatcherOptions { Debounce = TimeSpan.FromMilliseconds(400) }
        );

        var folder = Path.Combine(repository, "node_modules");
        Directory.CreateDirectory(folder);
        for (var i = 0; i < 300; i++)
            await File.WriteAllTextAsync(Path.Combine(folder, $"f{i}.js"), "x");

        Assert.Equal(RepositoryChangeKind.WorkingTree, await events.CollectAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(1, events.Count);
    }

    [Fact]
    public async Task A_suppressed_write_ends_with_one_full_refresh()
    {
        var repository = await RepositoryAsync();
        var (watcher, events) = Start(await LayoutAsync(repository));

        using (watcher.SuppressDuringWrite())
        {
            await _environment.CommitFileAsync(repository, "b.txt", "b\n", "second");
            Assert.Equal(RepositoryChangeKind.None, await events.CollectAsync(TimeSpan.FromSeconds(1)));
        }

        Assert.Equal(RepositoryChangeKind.Full, await events.CollectAsync(TimeSpan.FromSeconds(1)));
        Assert.Equal(1, events.Count);
    }

    [Fact]
    public async Task A_buffer_overflow_asks_for_a_full_refresh()
    {
        var (watcher, events) = Start(await LayoutAsync(await RepositoryAsync()));

        watcher.OverflowForTest();

        Assert.Equal(RepositoryChangeKind.Full, await events.WaitForAsync(RepositoryChangeKind.Full));
    }

    [Fact]
    public async Task A_linked_worktree_watches_its_work_tree_and_the_shared_git_dir()
    {
        var repository = await RepositoryAsync();
        var linked = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(repository, "worktree", "add", "-q", "-b", "side", linked);
        var layout = await LayoutAsync(linked);
        var (watcher, events) = Start(layout);

        await File.WriteAllTextAsync(Path.Combine(repository, "main-only.txt"), "not ours\n");
        var mainWorkTree = await events.CollectAsync(TimeSpan.FromSeconds(1));
        await _environment.GitAsync(repository, "branch", "from-main");
        var sharedRefs = await events.WaitForAsync(RepositoryChangeKind.Refs);
        await File.WriteAllTextAsync(Path.Combine(linked, "a.txt"), "edited\n");
        var ownWorkTree = await events.WaitForAsync(RepositoryChangeKind.WorkingTree);

        Assert.Equal(2, watcher.Roots.Count);
        Assert.Equal(RepositoryChangeKind.None, mainWorkTree);
        Assert.True(sharedRefs.HasFlag(RepositoryChangeKind.Refs), sharedRefs.ToString());
        Assert.True(ownWorkTree.HasFlag(RepositoryChangeKind.WorkingTree), ownWorkTree.ToString());
    }

    [Fact]
    public async Task Polling_mode_reports_git_dir_changes_and_asks_for_status()
    {
        var repository = await RepositoryAsync();
        var (watcher, events) = Start(
            await LayoutAsync(repository),
            new RepositoryWatcherOptions
            {
                Debounce = TimeSpan.FromMilliseconds(50),
                PollingInterval = TimeSpan.FromMilliseconds(200),
            },
            forcePolling: true
        );

        await _environment.GitAsync(repository, "branch", "polled");
        var kinds = await events.WaitForAsync(RepositoryChangeKind.Refs | RepositoryChangeKind.WorkingTree);

        Assert.True(watcher.UsesPolling);
        Assert.Equal(
            RepositoryChangeKind.Refs | RepositoryChangeKind.WorkingTree,
            kinds & (RepositoryChangeKind.Refs | RepositoryChangeKind.WorkingTree)
        );
    }

    [Fact]
    public async Task A_throwing_handler_neither_stops_later_events_nor_starves_other_handlers()
    {
        var repository = await RepositoryAsync();
        var watcher = new RepositoryWatcher(await LayoutAsync(repository), Fast);
        _watchers.Add(watcher);
        var failing = 0;
        var healthy = 0;
        watcher.Changed += (_, _) =>
        {
            Interlocked.Increment(ref failing);
            throw new InvalidOperationException("handler failure");
        };
        watcher.Changed += (_, _) => Interlocked.Increment(ref healthy);
        watcher.Start();

        watcher.NotifyForTest(Path.Combine(repository, "a.txt"));
        await WaitUntilAsync(() => Volatile.Read(ref healthy) == 1);
        watcher.NotifyForTest(Path.Combine(repository, "a.txt"));
        await WaitUntilAsync(() => Volatile.Read(ref healthy) == 2);

        Assert.Equal((2, 2), (failing, healthy));
    }

    [Fact]
    public async Task A_start_that_fails_on_one_root_leaves_nothing_running_and_can_be_retried()
    {
        var workTree = _environment.CreateDirectory("work");
        var gitDir = Path.Combine(_environment.Root, "elsewhere", "git");
        var layout = new RepositoryLayout(workTree, gitDir, gitDir, false, false, true, ObjectFormat.Sha1, RefStorage.Files);
        var watcher = new RepositoryWatcher(layout, Fast);
        _watchers.Add(watcher);
        var events = new Events(watcher);

        Assert.ThrowsAny<ArgumentException>(watcher.Start);
        await File.WriteAllTextAsync(Path.Combine(workTree, "before.txt"), "x");
        var whileFailed = await events.CollectAsync(TimeSpan.FromSeconds(1));
        Directory.CreateDirectory(gitDir);
        watcher.Start();
        await File.WriteAllTextAsync(Path.Combine(workTree, "after.txt"), "x");
        var afterRetry = await events.WaitForAsync(RepositoryChangeKind.WorkingTree);

        Assert.Equal(RepositoryChangeKind.None, whileFailed);
        Assert.Equal(RepositoryChangeKind.WorkingTree, afterRetry);
    }

    [Fact]
    public async Task Disposing_stops_events_and_start_is_idempotent_until_then()
    {
        var repository = await RepositoryAsync();
        var (watcher, events) = Start(await LayoutAsync(repository));

        watcher.Start();
        watcher.Dispose();
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "after dispose\n");

        Assert.Equal(RepositoryChangeKind.None, await events.CollectAsync(TimeSpan.FromSeconds(1)));
        Assert.Throws<ObjectDisposedException>(() => watcher.Start());
        watcher.Dispose();
    }

    [Fact]
    public async Task Options_are_validated()
    {
        var layout = await LayoutAsync(await RepositoryAsync());

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RepositoryWatcher(layout, new RepositoryWatcherOptions { PollingInterval = TimeSpan.Zero })
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RepositoryWatcher(layout, new RepositoryWatcherOptions { Debounce = TimeSpan.FromSeconds(-1) })
        );
        Assert.Equal(TimeSpan.FromMilliseconds(300), new RepositoryWatcherOptions().Debounce);
        Assert.Equal(TimeSpan.FromSeconds(5), new RepositoryWatcherOptions().PollingInterval);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition() && clock.Elapsed < TimeSpan.FromSeconds(5))
            await Task.Delay(20);
    }

    public void Dispose()
    {
        foreach (var watcher in _watchers)
            watcher.Dispose();
        _environment.Dispose();
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.RepositoryWatcherTests`
Expected: build fails with CS0246 (`RepositoryWatcher` could not be found).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Watching/RepositoryWatcher.cs`:

```csharp
using Darkraise.Git.Layout;

namespace Darkraise.Git.Watching;

// Raises Changed on a thread-pool thread; handlers marshal to their own thread and must not block on a
// thread that is calling SuppressDuringWrite or Dispose (see ChangeDebouncer). A handler that throws is
// ignored, because an exception on the timer thread would end the process.
public sealed class RepositoryWatcher : IDisposable
{
    private const int BufferSize = 64 * 1024;

    private readonly object _gate = new();
    private readonly RepositoryLayout _layout;
    private readonly RepositoryWatcherOptions _options;
    private readonly ChangeDebouncer _debouncer;
    private readonly List<FileSystemWatcher> _watchers = [];
    private Timer? _pollTimer;
    private GitDirSnapshot? _snapshot;
    private int _polling;
    private bool _started;
    private bool _disposed;

    public RepositoryWatcher(RepositoryLayout layout, RepositoryWatcherOptions? options = null)
        : this(layout, options, forcePolling: false) { }

    internal RepositoryWatcher(RepositoryLayout layout, RepositoryWatcherOptions? options, bool forcePolling)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _layout = layout;
        _options = options ?? new RepositoryWatcherOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.Debounce, TimeSpan.Zero, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.PollingInterval, TimeSpan.Zero, nameof(options));

        Roots = RepositoryChangeClassifier.WatchRoots(layout);
        UsesPolling = forcePolling || RepositoryChangeClassifier.RequiresPolling(layout);
        _debouncer = new ChangeDebouncer(_options.Debounce, Raise);
    }

    public event EventHandler<RepositoryChangedEventArgs>? Changed;

    internal IReadOnlyList<string> Roots { get; }

    internal bool UsesPolling { get; }

    public IDisposable SuppressDuringWrite() => _debouncer.Suppress();

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
                return;

            if (UsesPolling)
            {
                _snapshot = GitDirSnapshot.Capture(_layout);
                _pollTimer = new Timer(
                    static state => ((RepositoryWatcher)state!).Poll(),
                    this,
                    _options.PollingInterval,
                    _options.PollingInterval
                );
                _started = true;
                return;
            }

            // All roots or none: a root that cannot be watched undoes the ones already started, so Start can be retried.
            try
            {
                foreach (var root in Roots)
                    _watchers.Add(CreateWatcher(root));
            }
            catch
            {
                foreach (var watcher in _watchers)
                    watcher.Dispose();
                _watchers.Clear();
                throw;
            }
            _started = true;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            foreach (var watcher in _watchers)
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
            _watchers.Clear();
            _pollTimer?.Dispose();
            _pollTimer = null;
        }
        _debouncer.Dispose();
    }

    internal void NotifyForTest(string fullPath) => OnPath(fullPath);

    internal void OverflowForTest() => _debouncer.Add(RepositoryChangeKind.Full);

    private FileSystemWatcher CreateWatcher(string root)
    {
        var watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = BufferSize,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        // A directory's own change notice only echoes a change to one of its entries, which is reported itself.
        watcher.Changed += (_, e) =>
        {
            if (!Directory.Exists(e.FullPath))
                OnPath(e.FullPath);
        };
        watcher.Created += (_, e) => OnPath(e.FullPath);
        watcher.Deleted += (_, e) => OnPath(e.FullPath);
        watcher.Renamed += (_, e) =>
        {
            OnPath(e.OldFullPath);
            OnPath(e.FullPath);
        };
        // A buffer overflow loses events, so everything must be re-read.
        watcher.Error += (_, _) => _debouncer.Add(RepositoryChangeKind.Full);
        watcher.EnableRaisingEvents = true;
        return watcher;
    }

    private void OnPath(string fullPath) => _debouncer.Add(RepositoryChangeClassifier.Classify(_layout, fullPath));

    // Network locations cannot report work-tree edits cheaply, so every poll asks for a status refresh too.
    private void Poll()
    {
        if (Interlocked.Exchange(ref _polling, 1) == 1)
            return;
        try
        {
            GitDirSnapshot? previous;
            lock (_gate)
            {
                if (_disposed)
                    return;
                previous = _snapshot;
            }
            var current = GitDirSnapshot.Capture(_layout);
            lock (_gate)
            {
                if (_disposed)
                    return;
                _snapshot = current;
            }
            var changed = previous is null ? RepositoryChangeKind.None : previous.Compare(current);
            _debouncer.Add(changed | RepositoryChangeKind.WorkingTree);
        }
        finally
        {
            Volatile.Write(ref _polling, 0);
        }
    }

    // Each handler is called on its own, so one that throws neither ends the process nor starves the others.
    private void Raise(RepositoryChangeKind kinds)
    {
        if (Changed is not { } changed)
            return;
        var args = new RepositoryChangedEventArgs(kinds);
        foreach (var handler in changed.GetInvocationList())
        {
            try
            {
                ((EventHandler<RepositoryChangedEventArgs>)handler)(this, args);
            }
            catch (Exception)
            {
                // See the class comment: the watcher must outlive a failing handler.
            }
        }
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.RepositoryWatcherTests`
Expected: PASS, 12 tests.

- [ ] **Step 5: Check the timing-sensitive suites for flakiness**

Run this three times: `tools/test.sh Darkraise.Tests.Git.RepositoryWatcherTests`
Expected: PASS, 12 tests, every time. A test that fails once in three runs is a defect to fix (most likely a wait that is too short or an event that arrives late), not a test to retry.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Watching/RepositoryWatcher.cs tests/Darkraise.Tests/Git/RepositoryWatcherTests.cs
git add src/Darkraise/Git/Watching/RepositoryWatcher.cs tests/Darkraise.Tests/Git/RepositoryWatcherTests.cs
git commit -m "feat(git): watch repositories for changes"
```

---

### Task 17: Move CommitGraph into Win32UI

**Files:**
- Create (copied by script): `src/Darkraise.Win32UI/Controls/CommitGraphRow.cs`, `src/Darkraise.Win32UI/Controls/CommitGraphGeometry.cs`, `src/Darkraise.Win32UI/Controls/CommitGraph.cs`
- Create (copied by script): `tests/Darkraise.Tests/Win32UI/CommitGraphGeometryTests.cs`, `tests/Darkraise.Tests/Win32UI/CommitGraphTests.cs`, `tests/Darkraise.Tests/Win32UI/CommitGraphRecorder.cs`

**Interfaces:**
- Consumes: Sourced plan A1's executed files under `../sourced` (Global Constraints); F0's `GraphRow`, `LaneLayoutBuilder`
- Produces: `RefBadgeKind`, `RefBadge`, `CommitGraphRow`, `CommitGraphRowEventArgs`, `CommitGraph` in `Darkraise.Win32UI.Controls`, and `CommitGraphRecorder` (Contracts, Task 17)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

The files are copied from Sourced, not retyped, so whatever A1's execution and review settled on moves unchanged. The scripts make only these edits: the namespace; `protected override` becomes `protected internal override` on the 11 `Control` hooks (they are `protected internal virtual` in the framework, CS0507 otherwise); one comment that says the file will move is dropped; and three DRUI020 exemptions are added, because the framework's theme-literal analyzer (an error in `Darkraise.Win32UI/Controls`) rejects the graph's fixed geometry literals, which it does not check in Sourced. The test recorder is renamed because `Darkraise.Tests.Win32UI.RecordingDrawingContext` already exists.

- [ ] **Step 1: Copy the tests**

Run from the framework root (`../sourced` is the Sourced repository next to it):

```bash
SRC=../sourced
for f in src/Sourced/Controls/CommitGraphRow.cs src/Sourced/Controls/CommitGraphGeometry.cs src/Sourced/Controls/CommitGraph.cs \
         tests/Sourced.Tests/Controls/CommitGraphGeometryTests.cs tests/Sourced.Tests/Controls/CommitGraphTests.cs \
         tests/Sourced.Tests/Controls/RecordingDrawingContext.cs; do
  test -f "$SRC/$f" || { echo "STOP: $SRC/$f is missing (plan A1 has not been executed)"; exit 1; }
done
T=tests/Darkraise.Tests/Win32UI
for name in CommitGraphGeometryTests CommitGraphTests RecordingDrawingContext; do
  target=$name
  [ "$name" = RecordingDrawingContext ] && target=CommitGraphRecorder
  sed -e 's/^namespace Sourced\.Tests\.Controls;/namespace Darkraise.Tests.Win32UI;/' \
      -e 's/^using Sourced\.Controls;$/using Darkraise.Win32UI.Controls;/' \
      -e 's/\bRecordingDrawingContext\b/CommitGraphRecorder/g' \
      -e 's/\bRecordingPathBuilder\b/CommitGraphPathRecorder/g' \
      "$SRC/tests/Sourced.Tests/Controls/$name.cs" | awk '!(/^using / && seen[$0]++)' > "$T/$target.cs"
done
grep -ln "Sourced" "$T"/CommitGraph*.cs || echo "MOVED-TESTS-OK"
```

Expected: `MOVED-TESTS-OK` and no `STOP:` line. A `STOP:` line means A1 has not been executed: stop and report.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh Darkraise.Tests.Win32UI.CommitGraph`
Expected: build fails with CS0246 (`CommitGraphRow` / `CommitGraph` could not be found).

- [ ] **Step 3: Copy the control**

```bash
SRC=../sourced
if grep -n "Sourced\.[A-Z]" "$SRC"/src/Sourced/Controls/CommitGraph*.cs | grep -v "Sourced\.Controls"; then
  echo "STOP: the control depends on Sourced code outside Sourced.Controls"; exit 1
fi
D=src/Darkraise.Win32UI/Controls
for name in CommitGraphRow CommitGraphGeometry CommitGraph; do
  sed -e 's/^namespace Sourced\.Controls;/namespace Darkraise.Win32UI.Controls;/' \
      -e 's/^using static Sourced\.Controls\./using static Darkraise.Win32UI.Controls./' \
      -e '/^using Darkraise\.Win32UI\.Controls;$/d' \
      -e 's/^    protected override /    protected internal override /' \
      -e '/Written against Darkraise\.\* and the BCL only/d' \
      "$SRC/src/Sourced/Controls/$name.cs" > "$D/$name.cs"
done
G="$D/CommitGraphGeometry.cs"
sed -i -e 's/^using Darkraise\.Git\.Graph;$/using Darkraise.Git.Graph;\nusing Darkraise.Win32UI.Theming;/' \
       -e 's/^internal static class CommitGraphGeometry$/[ThemeExempt(\n    "commit-graph row geometry: lane pitch, dot, badge and column metrics are drawing geometry sized to the "\n        + "RowHeight and LaneWidth contract, not page spacing"\n)]\ninternal static class CommitGraphGeometry/' "$G"
C="$D/CommitGraph.cs"
sed -i -e 's/^    private const float TextGap = 2f;$/    [ThemeExempt("gap between the graph lanes and the first badge or subject: part of the row geometry")]\n    private const float TextGap = 2f;/' \
       -e 's/^\(        ctx\.FillRoundedRectWithBorder(placement\.X, y, placement\.Width, BadgeHeight, 3f, fill, color, 1f);\)$/#pragma warning disable DRUI020 \/\/ badge corner radius is badge-shape geometry at the fixed 16 px badge height\n\1\n#pragma warning restore DRUI020/' \
       -e 's/^\(        ctx\.FillRoundedRect(x, y, AvatarSize, AvatarSize, 2f, ColorFor(AuthorColor(author)));\)$/#pragma warning disable DRUI020 \/\/ avatar corner radius is avatar-shape geometry at the fixed 14 px avatar size\n\1\n#pragma warning restore DRUI020/' "$C"
echo "overrides: $(grep -c 'protected internal override' "$C")"
echo "exemptions: $(grep -c 'ThemeExempt(' "$G" "$C" | tr '\n' ' ')"
echo "pragmas: $(grep -c '^#pragma warning disable DRUI020' "$C")"
grep -ln "Sourced" "$D"/CommitGraph*.cs || echo "MOVED-CONTROL-OK"
```

Expected: `overrides: 11`, `exemptions:` with 1 for each file, `pragmas: 2`, then `MOVED-CONTROL-OK`. A `STOP:` line means the control gained a Sourced dependency during A1's execution: stop and report. If `overrides`, `exemptions` or `pragmas` differ, A1's executed control differs from A1's plan; Step 4's build shows what still needs attention.

- [ ] **Step 4: Build Win32UI**

Run: `tools/build.sh --warnings src/Darkraise.Win32UI/Darkraise.Win32UI.csproj`
Expected: `errors: 0`, and no listed warning names a `CommitGraph*.cs` file. If a CS0507 remains, change that override to `protected internal override`. If a DRUI020 remains on a `CommitGraph*.cs` line, bracket that one statement with `#pragma warning disable DRUI020 // <the shape or metric it draws>` and `#pragma warning restore DRUI020`, as Step 3 does for the two radii, and list each such line in your report. Change nothing else.

- [ ] **Step 5: Run the tests to verify they pass**

```bash
csharpier format src/Darkraise.Win32UI/Controls/CommitGraphRow.cs src/Darkraise.Win32UI/Controls/CommitGraphGeometry.cs src/Darkraise.Win32UI/Controls/CommitGraph.cs tests/Darkraise.Tests/Win32UI/CommitGraphGeometryTests.cs tests/Darkraise.Tests/Win32UI/CommitGraphTests.cs tests/Darkraise.Tests/Win32UI/CommitGraphRecorder.cs
tools/test.sh Darkraise.Tests.Win32UI.CommitGraph
```

Expected: PASS, 55 tests (37 in `CommitGraphGeometryTests` counting theory rows, 18 in `CommitGraphTests`), the counts A1's plan specifies. If A1's executed test files hold a different number of facts and theory rows, the total is that number, with 0 failed; report it.

- [ ] **Step 6: Confirm the public API matches program contracts 5.1**

```bash
grep -nE '^public (enum|sealed record|sealed class) ' src/Darkraise.Win32UI/Controls/CommitGraphRow.cs src/Darkraise.Win32UI/Controls/CommitGraph.cs
grep -nE '^    public ' src/Darkraise.Win32UI/Controls/CommitGraph.cs | grep -vE 'override'
```

Expected: the first command lists `RefBadgeKind`, `RefBadge`, `CommitGraphRow`, `CommitGraphRowEventArgs` and `CommitGraph`; the second lists exactly `CommitGraph()`, `SelectionChanged`, `RowActivated`, `ContextMenuRequested`, `Rows`, `SelectedIndex`, `RowHeight`, `LaneWidth`, `AuthorColumnWidth`, `ShaColumnWidth`, `DateColumnWidth`, `LaneColor`, `AppendRows` and `ScrollToIndex`. Anything else means A1's control drifted from the contract: stop and report.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/CommitGraphRow.cs src/Darkraise.Win32UI/Controls/CommitGraphGeometry.cs src/Darkraise.Win32UI/Controls/CommitGraph.cs tests/Darkraise.Tests/Win32UI/CommitGraphGeometryTests.cs tests/Darkraise.Tests/Win32UI/CommitGraphTests.cs tests/Darkraise.Tests/Win32UI/CommitGraphRecorder.cs
git commit -m "feat(win32ui): move CommitGraph from Sourced" -m "Copied from Sourced.Controls with the namespace changed, the Control
hooks made protected internal, and DRUI020 exemptions for the graph's
fixed geometry. The public API is unchanged."
```

---

### Task 18: CommitGraph demo page

**Files:**
- Create: `samples/Darkraise.Win32UIDemo/Demos/CommitGraphDemos.cs`
- Modify: `samples/Darkraise.Win32UIDemo/ComponentDemos.cs` (the `All` list)

**Interfaces:**
- Consumes: `CommitGraph`, `CommitGraphRow`, `RefBadge`, `RefBadgeKind` (Task 17); F0's `LaneLayoutBuilder`; the demo's `ComponentDemos.Entry`, `Page`, `Section`
- Produces: the `CommitGraph` demo page (Contracts, Task 18)

**Implementer:** dr-superpowers:impl-sonnet-low
**Executor:** codex gpt-6-sol / low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

The framework's standing rule: every new control ships with a demo entry built with `ComponentDemos.Section(heading, code, ...)`, and a visual change is looked at through `tools/capture.sh` before it is reported done. A demo has no unit test; the capture is the check.

- [ ] **Step 1: Write the demo page**

Create `samples/Darkraise.Win32UIDemo/Demos/CommitGraphDemos.cs`:

```csharp
namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;

internal static class CommitGraphDemos
{
    private const string DefaultCode = """
        var layout = LaneLayoutBuilder.Compute(commits);   // (sha, parents) in topological order
        var graph = new CommitGraph
        {
            Height = 320,
            Rows = commits.Select((c, i) => new CommitGraphRow(
                c.Sha, c.Sha[..8], c.Subject, c.Author, c.When, layout[i], c.Badges, IsHead: i == 0)).ToArray(),
        };
        graph.SelectionChanged += (_, _) => status.Text = graph.Rows[graph.SelectedIndex].Subject;
        """;

    private const string PaletteCode = """
        // Lane and badge colors default to the theme's chart palette; LaneColor maps them yourself.
        // Negative colors are free for badge kinds (here: tags).
        graph.LaneColor = color =>
        {
            var tokens = ThemeManager.Current;
            if (color < 0)
                return tokens.ForegroundMuted;
            Color[] lanes = [tokens.Primary.Base, tokens.Success.Base, tokens.Warning.Base, tokens.Info.Base, tokens.Destructive.Base];
            return lanes[color % lanes.Length];
        };
        """;

    private sealed record SampleCommit(string Sha, string Subject, string Author, string[] Parents, RefBadge[] Badges);

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "CommitGraph",
            IconKind.GitCommitVertical,
            () =>
                Page(
                    "CommitGraph",
                    "Virtualized commit list with graph lanes, ref badges, author, SHA and date columns. "
                        + "Click to select, double-click or Enter to activate, right-click or the Menu key for a context menu.",
                    BuildDefault(),
                    BuildPalette()
                )
        );
    }

    // Two feature branches and a hotfix merged back into main, then twenty linear commits so the list scrolls.
    private static SampleCommit[] Commits()
    {
        var commits = new List<SampleCommit>
        {
            new(
                "c9",
                "Merge branch 'feature/graph'",
                "Ada Lovelace",
                ["c8", "f3"],
                [
                    new RefBadge("HEAD", RefBadgeKind.Head, 0),
                    new RefBadge("main", RefBadgeKind.CurrentBranch, 0),
                    new RefBadge("origin/main", RefBadgeKind.RemoteBranch, 0),
                ]
            ),
            new(
                "f3",
                "feat(graph): paint hollow merge dots",
                "Grace Hopper",
                ["f2"],
                [new RefBadge("feature/graph", RefBadgeKind.LocalBranch, 1)]
            ),
            new("c8", "fix(log): keep the real parents", "Alan Turing", ["c7"], []),
            new(
                "f2",
                "feat(graph): colour lanes from the palette",
                "Grace Hopper",
                ["f1"],
                [new RefBadge("wip", RefBadgeKind.Stash, -1)]
            ),
            new("c7", "Merge branch 'hotfix'", "Ada Lovelace", ["c6", "h1"], []),
            new("h1", "fix: guard against empty rows", "Linus Torvalds", ["c6"], [new RefBadge("v0.9.1", RefBadgeKind.Tag, -1)]),
            new("f1", "feat(graph): lay out the first lanes", "Grace Hopper", ["c6"], []),
            new(
                "c6",
                "docs: describe the lane layout",
                "Margaret Hamilton",
                ["c5"],
                [new RefBadge("v0.9", RefBadgeKind.Tag, -1)]
            ),
        };
        for (var i = 5; i >= 1; i--)
            commits.Add(
                new(
                    $"c{i}",
                    $"refactor(engine): step {i} of the runner rewrite",
                    i % 2 == 0 ? "Alan Turing" : "Barbara Liskov",
                    i > 1 ? [$"c{i - 1}"] : ["r15"],
                    []
                )
            );
        for (var i = 15; i >= 1; i--)
            commits.Add(new($"r{i}", $"chore: housekeeping {i}", "Dennis Ritchie", i > 1 ? [$"r{i - 1}"] : [], []));
        return commits.ToArray();
    }

    private static CommitGraphRow[] Rows()
    {
        var commits = Commits();
        var layout = LaneLayoutBuilder.Compute(commits.Select(commit => (commit.Sha, (IReadOnlyList<string>)commit.Parents)));
        var start = new DateTimeOffset(2026, 10, 5, 18, 0, 0, TimeSpan.FromHours(7));
        return commits
            .Select(
                (commit, i) =>
                {
                    var sha = string.Concat(Enumerable.Repeat(commit.Sha.PadLeft(4, '0'), 10));
                    return new CommitGraphRow(
                        sha,
                        sha[..8],
                        commit.Subject,
                        commit.Author,
                        start.AddHours(-3 * i),
                        layout[i],
                        commit.Badges,
                        i == 0
                    );
                }
            )
            .ToArray();
    }

    private static Control BuildDefault()
    {
        var status = new Label { Text = "Selected: none", TextColor = ThemeColor.Muted };
        var graph = new CommitGraph { Height = 320, Rows = Rows() };
        graph.SelectionChanged += (_, _) =>
            status.Text = graph.SelectedIndex < 0 ? "Selected: none" : $"Selected: {graph.Rows[graph.SelectedIndex].Subject}";
        graph.RowActivated += (_, e) => status.Text = $"Activated: {graph.Rows[e.Index].ShortSha}";
        graph.ContextMenuRequested += (_, e) => status.Text = $"Context menu for {graph.Rows[e.Index].ShortSha}";
        graph.SelectedIndex = 0;
        return Section("Lanes, merges and ref badges", DefaultCode, graph, status);
    }

    private static Control BuildPalette()
    {
        var graph = new CommitGraph
        {
            Height = 220,
            Rows = Rows(),
            LaneColor = color =>
            {
                var tokens = ThemeManager.Current;
                if (color < 0)
                    return tokens.ForegroundMuted;
                Color[] lanes =
                [
                    tokens.Primary.Base,
                    tokens.Success.Base,
                    tokens.Warning.Base,
                    tokens.Info.Base,
                    tokens.Destructive.Base,
                ];
                return lanes[color % lanes.Length];
            },
        };
        return Section("Custom lane palette (LaneColor)", PaletteCode, graph);
    }
}
```

- [ ] **Step 2: Register it**

In `samples/Darkraise.Win32UIDemo/ComponentDemos.cs`, in the `All` list, insert this line directly after `        .. DataDemos.Entries(),`:

```csharp
        .. CommitGraphDemos.Entries(),
```

- [ ] **Step 3: Build the demo**

Run: `tools/build.sh --warnings samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`
Expected: `errors: 0`; no listed warning names `CommitGraphDemos.cs`.

- [ ] **Step 4: Capture the page in both themes and look at it**

Run: `tools/capture.sh --mode dark,light CommitGraph`
Expected: `captured 2 page(s)` and two PNG paths. Open both PNGs and confirm, in each theme: the first graph shows colored lane lines with curved lane changes; the two merge rows (`Merge branch 'feature/graph'`, `Merge branch 'hotfix'`) have hollow dots; the first row shows the `HEAD` and `main` badges with the check icon on `main`; the `feature/graph`, `wip` (archive icon) and `v0.9.1`/`v0.9` (tag icon) badges appear on their rows; the conventional-commit prefixes (`feat(graph):`, `fix(log):`) are bold; each row has an author avatar letter, an 8-character SHA in a monospace font, and a date; the first row carries the selection fill; and the text under the graph reads `Selected: Merge branch 'feature/graph'`. Any missing item is a defect to fix before committing. `tools/capture.sh` kills the demo process it started; check that no `Darkraise.Win32UIDemo` process you started is still running.

- [ ] **Step 5: Commit**

```bash
csharpier format samples/Darkraise.Win32UIDemo/Demos/CommitGraphDemos.cs samples/Darkraise.Win32UIDemo/ComponentDemos.cs
git add samples/Darkraise.Win32UIDemo/Demos/CommitGraphDemos.cs samples/Darkraise.Win32UIDemo/ComponentDemos.cs
git commit -m "docs(demo): add the CommitGraph demo page"
```

---

### Task 19: Documentation and final verification

**Files:**
- Modify: `CLAUDE.md` (the `Namespaces:` line of the `### Git Utilities` section and the `` `Git` (...) `` entry of the `## Namespace Conventions` paragraph, both as plans F0 to F2 left them)

**Interfaces:**
- Consumes: every earlier task; the baseline logs from Task 1
- Produces: nothing

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: Add the new namespaces to CLAUDE.md**

Plans F1 and F2 also edit these two places, so append to whatever list is there instead of replacing fixed text. Run from the framework root:

```bash
python - <<'EOF'
import re
path = "CLAUDE.md"
text = open(path, encoding="utf-8").read()
added = ", `.Watching`, `.Diff`, `.Blame`, `.Trees`, `.Listing`, `.State`, `.Scanning`"
utilities = re.compile(r"(Namespaces: `Darkraise\.Git\.Execution`(?:, `\.[A-Za-z]+`)*)\.")
conventions = re.compile(r"(`Git` \(`\.Execution`(?:, `\.[A-Za-z]+`)*)\)")
if len(utilities.findall(text)) != 1 or len(conventions.findall(text)) != 1:
    raise SystemExit("STOP: CLAUDE.md does not hold exactly one of each namespace list")
text = utilities.sub(lambda m: m.group(1) + added + ".", text)
text = conventions.sub(lambda m: m.group(1) + added + ")", text)
open(path, "w", encoding="utf-8", newline="\n").write(text)
print("UPDATED")
EOF
grep -n '`.Watching`' CLAUDE.md
```

Expected: `UPDATED`, then two lines: the `Namespaces:` line of `### Git Utilities` and the `## Namespace Conventions` line, each now ending its list with `` `.Watching`, `.Diff`, `.Blame`, `.Trees`, `.Listing`, `.State`, `.Scanning` ``. A `STOP:` line means plans F0 to F2 left different text: stop and report it.

Then, in `CLAUDE.md`'s `### Git Utilities` section, add this paragraph directly after the paragraph that starts with `Namespaces: \`Darkraise.Git.Execution\``:

```markdown
Browsing readers are static classes over the same runner and layout: `GitDiff` + `UnifiedDiffParser`
(`FileDiff`/`DiffHunk`/`DiffLine`, truncated at `DiffOptions.MaxLines`/`MaxBytes`), `GitBlame`, `GitTree`,
`GitListing` (branches, remotes, tags, stashes, submodules, worktrees), `OperationStateReader` (files only) and
`RepositoryScanner`. `RepositoryWatcher` raises debounced `RepositoryChangeKind` flags on a thread-pool thread;
wrap the host's own writes in `SuppressDuringWrite()` to get one `Full` change afterwards. The `CommitGraph`
control lives in `Darkraise.Win32UI.Controls`.
```

- [ ] **Step 2: Confirm no IL or AOT warnings were introduced**

Run: `tools/build.sh --warnings src/Darkraise/Darkraise.csproj`
Expected: build succeeds; no listed warning names a file under `src/Darkraise/Git/Watching/`, `Diff/`, `Blame/`, `Trees/`, `Listing/`, `State/` or `Scanning/`, or `src/Darkraise/Git/Log/CommitInfo.cs` / `GitLog.cs`.

- [ ] **Step 3: Run the Git tests and the moved control tests**

```bash
tools/test.sh Darkraise.Tests.Git
tools/test.sh Darkraise.Tests.Win32UI.CommitGraph
```

Expected: 0 failed in both. The Git run's `Passed:` count is the count recorded in Task 1's `baseline-git.log` plus 185 (9 + 12 + 9 + 13 + 8 + 5 + 6 + 8 + 5 + 6 + 12 + 4 + 63 + 8 + 5 + 12 for Tasks 1-16); the CommitGraph run passes the count Task 17 reported (55 with A1's planned tests).

- [ ] **Step 4: Run the full suite and compare with the baseline**

First run the suite as a background task and wait for its completion notification before going on:

```bash
tools/test.sh > .superpowers/sdd/2026-10-05-darkraise-git-browse-v0.2/final-test.log 2>&1
```

Then confirm the run completed, and only then compare failures with the baseline:

```bash
W=.superpowers/sdd/2026-10-05-darkraise-git-browse-v0.2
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
Expected: no `testhost`, `dotnet` build node or `Darkraise.Win32UIDemo` process that this plan's runs started. Stop any that are yours with `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`; never kill a process you did not start.

- [ ] **Step 6: Commit**

```bash
git add CLAUDE.md
git commit -m "docs(git): document the v0.2 browsing readers"
```
