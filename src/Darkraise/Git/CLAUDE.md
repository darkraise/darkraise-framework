# Git

The Git engine's parts, then how a host uses them: reading, browsing, writing, helpers, configuration and the scheduler.

- **Git/** - Engine: `GitRunner`/`GitProcess` (`Execution`), `RepositoryLocator`/`RepositoryLayout` (`Layout`), `RefStore` (`Refs`), `GitLog`/`GitCommitDetails` (`Log`), `LaneLayoutBuilder` (`Graph`); `GitConfigFile` reads a local config file. Host containment: `Darkraise.Win32UI.Git.WindowsJobContainment`.

### Git Utilities

```csharp
var git = await GitExecutable.ResolveAsync() ?? throw new InvalidOperationException("Git not found");
var runner = new GitRunner(git);                       // argv, fixed environment, tree kill by parent id; on Windows pass Containment = new WindowsJobContainment()
var open = await RepositoryLocator.OpenAsync(runner, @"D:\repo");
if (!open.Success) return;                             // open.Error: NotFound, NotARepository, DubiousOwnership
var refs = await RefStore.ReadAsync(runner, open.Layout);
var lanes = new LaneLayoutBuilder();
await foreach (var commit in GitHistory.ReadAsync(runner, open.Layout, LogQuery.AllRefs(refs)))
{
    var row = lanes.Add(commit.Sha, commit.Parents);   // lane, color and edges for one graph row
}
```

Managed object reads start no git process. Fall back to the CLI when the check is not `None`, when `TryRead`
returns false, or when it throws `InvalidDataException` (corrupt or unsupported data). Neither `Check` nor `TryRead`
throws for a file or directory that is missing, locked or access-denied: `TryRead` treats it as absent and returns
`false`, and `Check` treats it as absent too, except that an unreadable `packed-refs` or `refs/replace` reports
`ReplaceRefs`. A session is not thread-safe: use one session per batch. `TryRead` returns the whole object in one array,
so a valid object costs at least its full size in memory (a corrupt declared size allocates nothing large): read blobs
you expect to be huge with `git cat-file` instead. After an `InvalidDataException` fall back to the CLI for the whole
session, not for that object alone, because one bad pack makes every later `TryRead` throw, loose objects included.
Dispose the session first:

```csharp
GitObject? obj = null;
if (ObjectStoreSupport.Check(open.Layout) == ObjectStoreUnsupportedReason.None)
{
    var objects = ObjectDatabase.Open(open.Layout);    // resolves alternates once
    using var session = objects.OpenSession();         // holds pack handles: dispose before any write or gc
    try { if (!session.TryRead(sha, out obj)) obj = null; }
    catch (InvalidDataException) { obj = null; }
}
// obj is null: the session is disposed, so read the object with git instead
```

`GitHistory.ReadAsync` reads history without `git log` (refs, commit-graph, multi-pack-index, objects) and reads its
settings with one `git config` call; it yields exactly what `git log --topo-order` would; it falls back to `GitLog` by
itself when `GitHistory.Resolve` says `Git` or the walk cannot finish, and `LogSource.Git` forces git.
`tests/Darkraise.Core.Tests/Git/CrossCheck/` holds the harness that enforces the equality; set
`DARKRAISE_GIT_CROSSCHECK_REPOS` to `;`-separated repository paths to check real ones.

Namespaces: `Darkraise.Git.Execution`, `.Layout`, `.Refs`, `.Log`, `.Graph`, `.Objects`, `.Watching`, `.Diff`, `.Blame`, `.Trees`, `.Listing`, `.State`, `.Scanning`, `.Status`, `.Staging`, `.Commits`, `.Remotes`, `.Credentials`, `.Errors`, `.Writing`, `.Branching`, `.Stash`, `.Reflog`, `.Editing`, `.Rebase`, `.Conflicts`, `.Bisect`, `.Undo`, `.Worktrees`, `.Submodules`, `.Lfs`, `.Signing`, `.Flow`, `.Cleaning`, `.Archiving`, `.Patches`, `.Config`, `.Maintenance`. Reads set `GIT_OPTIONAL_LOCKS=0`;
pass `IsRead = false` on a `GitInvocation` that writes. Tests use `GitRunnerOptions.Isolation` so they never read the
owner's git config.

Browsing readers are static classes over the same runner and layout: `GitDiff` + `UnifiedDiffParser`
(`FileDiff`/`DiffHunk`/`DiffLine`, truncated at `DiffOptions.MaxLines`/`MaxBytes`), `GitBlame`, `GitTree`,
`GitListing` (branches, remotes, tags, stashes, submodules, worktrees), `OperationStateReader` (files only) and
`RepositoryScanner`. `GitDiff.ReadCommitPageAsync` and `ReadRangePageAsync` read many files under one
`DiffPageBudget`: the `DiffPage` holds at least one file unless it is `Complete`, and the host passes the changes it
did not get as the next page's list. `WriteCommitFilePatchAsync` and `WriteWorkTreePatchAsync` copy one file's raw
patch, uncapped, to a stream. `GitBlame.StreamAsync` yields `BlameBlock`s in git's order, not line order, counting the
raw blob's lines; `ReadAsync` reads that blob and fills its lines from the stream. `RepositoryWatcher` raises
debounced `RepositoryChangeKind` flags on a thread-pool thread. It watches the work tree and the git directory as
separate roots: a work-tree overflow reports `WorkingTree` (with a back-off), a git root's `Full`. With
`RepositoryWatcherOptions.IgnoreCheck` (`GitIgnoreCheck.Create`) events under ignored paths are dropped. Wrap the
host's own writes in `SuppressDuringWrite()`: by default one `Full` change follows, and with `ReportFullAfterWrite =
false` none does and the host refreshes what the `WriteSuppression`'s `Observed` names (trusting it for the work tree
only when `IsWorkTreeObserved`). `PollingPaused` stops a polling watcher's captures while nothing needs them. The
`CommitGraph`, `DiffView` and `MergeView` controls live in `Darkraise.Win32UI.Controls`; `DiffView` paints one
`FileDiff` and reports selected lines as `DiffLineRef`s for `PartialPatchBuilder`. It lays out a diff over 20,000
lines or 1,000,000 characters on the thread pool, so a host that needs the layout (its changes, its height) waits for
`LayoutChanged`. A truncated diff offers "Show anyway" (`ShowFullDiffRequested`) or, with `TooLargeAction =
OpenExternally`, the host's `OpenExternally` task, whose token is cancelled when the diff is replaced. `MergeView`
resolves one `ConflictDocument` into the text `GitConflicts.ResolveAsync` writes.

Writes return `GitOperationResult` (`Run` plus a `GitErrorKind` from `GitErrorClassifier`): `GitStaging` (paths,
`ApplyPatchAsync` with a `PartialPatchBuilder` patch for hunks and lines, `CreateSnapshotAsync` for discard
backups), `GitCommits` (message through `-F -`), `GitRemoteOperations` (fetch, pull `--ff-only` by default, push,
with `IProgress<GitProgress>`). `GitStatus` reads porcelain v2; `GitDiff.ReadWorkTreeAsync`/`ReadUntrackedAsync`
read local changes. Pass long path lists through `PathspecArguments`. Run a host's writes through
`GitWriteQueue.For(layout)`, and take `RepositoryWatcher.SuppressDuringWrite()` inside the queued turn, not around
the wait for it. `GitOperationControl.AbortAsync` ends the operation `OperationStateReader` reports. A host that
wants in-app credential prompts runs an `AskpassServer`, sets `GitRunnerOptions.AskpassExecutable` to its own exe
and `AskpassPipeName` to the server's pipe, and returns `AskpassClient.Run(args)` from `Main` when
`AskpassClient.IsHelperInvocation()`; `GitRunnerOptions.Observer` sees every run for a command log.

Branching writes return `GitOperationResult` too: `GitBranching` (checkout, branches, tags, merge, rebase,
cherry-pick, revert, reset, and `ContinueAsync`/`SkipAsync`/`AbortAsync` for the operation `OperationStateReader`
reports) and `GitStash`; `DeleteBranchAsync` and `GitStash.DropAsync` also return the commit they removed, so the
host can offer to restore it. `GitReflog.ReadAsync` lists entries newest first with both values (from the log file;
through `reflog show` for reftable, where `PreviousSha` is the next older retained entry's `Sha` and zeros mean the
oldest retained entry, which can differ from git's stored old value after an expiry or a delete).

A host that edits git's to-do lists and messages runs an `EditorServer` with its `IGitEditor`, sets
`GitRunnerOptions.EditorExecutable` to its own exe and `EditorPipeName` to the server's pipe, and returns
`EditorClient.Run(args)` from `Main` when `EditorClient.IsHelperInvocation()` — checked before
`AskpassClient.IsHelperInvocation()`, since git starts the editor as `<exe> --darkraise-editor <file>` with the
askpass variables inherited. Only a `GitInvocation` with `UseEditor` reaches the bridge; every other write keeps git's
`true` editor. `GitInteractiveRebase.StartAsync`/`ContinueAsync`/`SkipAsync` opt in; `RebaseTodo` parses and formats the
to-do list. `GitConflicts` lists unmerged paths, builds a `ConflictDocument` from `git merge-file --diff3`, and
resolves by content or side; `GitBisect` wraps `git bisect`; `GitUndo` lists reflog steps and undoes them with
`reset --keep`, `switch` or `branch --force`, refusing when the ref has moved since the step (`UndoEntry.ResultSha`).

Repository structure: `GitWorktrees` adds, locks, unlocks, prunes and removes linked worktrees (a locked one is
never removed, even with force; `HasUnreachableHeadAsync` warns before a remove or prune orphans detached work); `GitSubmodules` adds (allowing the file transport only for the URL the user typed),
updates, deinits, syncs and re-points submodules; `GitLfs` reports whether git-lfs is installed and set up, reads LFS
pointers and tracked patterns, and wraps `git lfs install/track/untrack/fetch/pull`; `GitSigning` maps `%G?` to
`SignatureStatus`; `GitFlow` implements git-flow's feature/release/hotfix model with plain git commands and resumes a
finish stopped by a conflict; `GitClean` previews and removes exactly the chosen entries (untracked, or ignored
ones when asked; the host backs them up first); `GitArchive` writes zip/tar/tar.gz/tgz; `GitPatches` writes `format-patch` files and applies patches
with `git apply` (`--check`, `--3way`). Tests that need git-lfs or gpg use `[LfsFact]`/`[GpgFact]` and skip without
them.

Configuration and maintenance: `GitConfig.ReadAsync` returns the effective configuration (`config --list -z
--show-origin --show-scope`; git evaluates includes) as a `GitConfigSnapshot` (`Get` returns the last value, `GetAll`
every value, `GetBool` git's boolean spellings); a host keeps one `GitConfigCache` per repository and calls `Invalidate`
on the watcher's `Config` change. `GitConfigFile` reads the local file only; its `Get`/`GetAll`/`GetBool` follow git's
own syntax (comments, quoting, repeated keys). `GitCommitGraph` checks for a commit-graph, writes one
(`--reachable --changed-paths`) and turns on `fetch.writeCommitGraph`. `GitInvocation.Timeout` kills a run's process
tree and surfaces as `TimeoutException`; `GitInvocation.StandardInputStream` streams stdin (never together with
`StandardInput`).

Runners share `GitProcessScheduler.Shared` (8 gits at once, 4 per repository, `Interactive` before `Visible` before
`Background`, and `Background` holding at most half of either limit); a run's slot is freed when git exits.
`ForRepository(key, priority)` binds a runner to one scheduler key and a priority function for its reads.
`GitProcessScheduler.Prioritize(GitPriority.Interactive)` marks the awaited flow of a user action, and
`Prioritize(null)` clears it for detached work started inside it. `Start` takes no slot. A helper handler (askpass,
editor) runs git through a runner with `Scheduler = null`, because the git waiting on it holds a slot.
`GitInvocation.ExpectedOutputBytes` sizes `RunAsync`'s output buffer and `MaxOutputBytes` caps it (`IsTruncated`);
`GitTree.ReadBlobPreviewAsync` reads a capped blob.
