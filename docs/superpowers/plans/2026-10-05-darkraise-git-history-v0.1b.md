# Darkraise.Git History v0.1b Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Read commit history without git: a commit-graph reader (single file and split chains), a multi-pack-index lookup in the object session, a commit parser and mailmap that reproduce `git log`'s fields, a walker that reproduces `git log --topo-order` exactly, and `GitHistory`, which uses all of it by default and falls back to `git log` whenever it cannot match git, proven by a cross-check harness.

**Architecture:** `GitHistory.ReadAsync` reads refs (F0's `RefStore`), asks git once for the effective `mailmap.*` settings, then walks every reachable commit, taking parents and dates from the commit-graph when present and from commit objects otherwise (shallow boundaries cut, as git does). It sorts them with git's own algorithm (`sort_in_topological_order` in graph order after a stable date sort of the starting commits), which is what git emits with or without a commit-graph. Only then does it stream `CommitInfo` in batches, each batch reading its commit objects through its own `ObjectReadSession`. Every reason to use `git log` instead is found before the first commit is produced. Code lives in core `Darkraise` under `src/Darkraise/Git/Objects/` and `src/Darkraise/Git/Log/`, BCL only.

**Tech Stack:** .NET 10 (`net10.0`), C# latest, `System.Text.CodePagesEncodingProvider` (in-box), `BinaryPrimitives`, xUnit 2.9 (`tests/Darkraise.Tests`), Git for Windows 2.53.0 for fixtures and as the oracle.

**Spec:** `../sourced/docs/superpowers/specs/2026-10-05-sourced-product-design.md`

**Execution:** subagent — `claude --model sonnet --effort high` — darkraise-framework's CLAUDE.md standing rule: "Plans are executed subagent-driven"; one task is heavy (Task 4) and seven carry Codex executor lines.

**Program:** `../sourced/docs/superpowers/specs/2026-10-05-sourced-product-design.md` — sub-project 1 of 3 — next: Sourced app
**Plan review:** 2026-10-05 — dr-superpowers:judge-opus — executability 18 / coherence 18 / coverage 18 / assumptions 17 (round 2)

> **External executors:** codex

## Global Constraints

- Work happens in `D:\Repositories\Personal\darkraise-framework` on branch `feat/git-history-v0.1b`, created in place from `master` after plan F1's branch (`feat/git-objects-v0.1b`) has been merged (no worktree: `darkraise-modder` and Sourced reference this repo by relative project path).
- Core `Darkraise` targets `net10.0`, uses only the .NET BCL, and has `IsAotCompatible=true`: no new `PackageReference` in `src/Darkraise`, no reflection, no `dynamic`; regular expressions use `[GeneratedRegex]`. `CodePagesEncodingProvider` ships in the shared framework, so it needs no package.
- New engine code lives in `src/Darkraise/Git/Objects/` (namespace `Darkraise.Git.Objects`) and `src/Darkraise/Git/Log/` (namespace `Darkraise.Git.Log`). The only existing source file this plan changes is F1's `src/Darkraise/Git/Objects/ObjectReadSession.cs` (Task 4).
- File-scoped namespaces, nullable enabled, `ArgumentNullException.ThrowIfNull` on public entry points, `CancellationToken cancellationToken = default` as the last parameter, `Async` suffix, `ConfigureAwait(false)` on every await in library code.
- No XML doc comments are required (CS1591 is suppressed). Add a code comment only when the reason is non-obvious.
- Git minimum version at runtime: 2.40. The test suite needs git 2.45+ (`GitTestEnvironment` checks this), and 2.47+ for F1's incremental multi-pack-index test, which `tools/test.sh Darkraise.Tests.Git` also runs. The development machine has 2.53.0.
- Tests: `tests/Darkraise.Tests/Git/`, namespace `Darkraise.Tests.Git`; the cross-check harness and corpus live in `tests/Darkraise.Tests/Git/CrossCheck/`, namespace `Darkraise.Tests.Git.CrossCheck`. xUnit 2.9. Git tests run real git through `GitTestEnvironment`'s isolated runner and never read the owner's global or system git config.
- Run tests with `tools/test.sh <filter>` (the filter becomes `FullyQualifiedName~<filter>`). Build with `tools/build.sh --warnings <project>`.
- Format every changed `.cs` file with `csharpier format <files>` before committing (the standalone CLI, not `dotnet csharpier`).
- Commits: `<type>(<scope>): <subject>`, imperative, ≤50 characters, local only. Never push.
- File-handle policy (spec 6.1): commit-graph, multi-pack-index and shallow files are read whole and closed at once (`FileShare.ReadWrite | FileShare.Delete`); pack handles exist only inside an `ObjectReadSession`; `GitHistory` opens one session for its walk and one per emitted batch, and disposes each before yielding that batch's commits, so no handle is held between batches or while the consumer is idle.
- The managed history path starts git only through F0's `RefStore` (its own reftable and tag-peeling rules), one `git config` query for `mailmap.file` and `mailmap.blob`, and the `GitLog` fallback.

## Contracts

All paths are relative to the darkraise-framework root. Program-contract names (`docs/superpowers/specs/2026-10-05-sourced-program-contracts.md` in the Sourced repository, section 3 "F2") are reproduced exactly.

**Consumed from plan F0** (on `master` before Task 1)
- `GitRunner { Task<GitRunResult> RunAsync(GitInvocation invocation, CancellationToken cancellationToken = default); }`; `GitInvocation(string WorkingDirectory, IReadOnlyList<string> Arguments) { bool IsRead = true; ReadOnlyMemory<byte>? StandardInput; }`; `GitRunResult(IReadOnlyList<string> Arguments, int ExitCode, byte[] StandardOutput, string StandardError, TimeSpan Duration) { bool Success; string OutputText; }`; `GitCommandException(GitRunResult result) { GitRunResult Result; }` (`Darkraise.Git.Execution`)
- `RepositoryLayout(string? WorkTree, string GitDir, string CommonDir, bool IsBare, bool IsLinkedWorktree, bool IsSubmodule, ObjectFormat ObjectFormat, RefStorage RefStorage) { string CommandDirectory; }`; `RepositoryLocator.OpenAsync(GitRunner, string path, CancellationToken) → Task<RepositoryOpenResult>`; `RepositoryOpenResult(RepositoryLayout? Layout, RepositoryOpenError Error, string? Message) { bool Success; }` with `[MemberNotNullWhen(true, nameof(Layout))]` on `Success` (`Darkraise.Git.Layout`)
- `RefStore.ReadAsync(GitRunner, RepositoryLayout, CancellationToken) → Task<RefSnapshot>`; `RefSnapshot(HeadState Head, IReadOnlyList<GitRef> Refs)`; `HeadState(string? Sha, string? Branch, bool IsDetached) { bool IsUnborn; }`; `GitRef(string Name, RefKind Kind, string ShortName, string Target, string? PeeledTarget, string? SymbolicTarget)` (`Darkraise.Git.Refs`)
- `GitSignature(string Name, string Email, DateTimeOffset When)`; `CommitInfo(string Sha, IReadOnlyList<string> Parents, GitSignature Author, GitSignature Committer, string Subject)`; `LogQuery(IReadOnlyList<string> Revisions, int? MaxCount = null) { static LogQuery AllRefs(RefSnapshot refs); }`; `GitLog.ReadAsync(GitRunner, RepositoryLayout, LogQuery, CancellationToken) → IAsyncEnumerable<CommitInfo>` — runs `git log --topo-order --no-show-signature -z --format=%H%n%P%n%aN%n%aE%n%aI%n%cN%n%cE%n%cI%n%s [--max-count=N] <revisions> --` (`Darkraise.Git.Log`)
- `LaneLayoutBuilder { GraphRow Add(string sha, IReadOnlyList<string> parents); }` (`Darkraise.Git.Graph`)
- `tests/Darkraise.Tests/Git/GitTestEnvironment.cs`: `internal sealed class GitTestEnvironment : IDisposable { string Root; string Home; GitRunner Runner; Task<string> GitAsync(string workingDirectory, params string[] arguments); Task<string> InitRepositoryAsync(string name, params string[] initArguments); Task<string> CommitFileAsync(string repository, string relativePath, string content, string message, params string[] commitArguments); }` — the isolated global config is `<Home>/.gitconfig` (`GIT_CONFIG_GLOBAL`), `HOME` is `Home`; `GitAsync` runs as a write and returns stdout without trailing newlines
- `tests/Darkraise.Tests/Git/GraphBenchmarkTests.cs`: `public sealed class BenchmarkFactAttribute : FactAttribute` — skips unless `DARKRAISE_GIT_BENCH=1`

**Consumed from plan F1** (on `master` before Task 1)
- `ObjectDatabase { static ObjectDatabase Open(RepositoryLayout layout); ObjectReadSession OpenSession(); internal IReadOnlyList<string> Directories; }` — `Directories` lists the repository's own objects directory first, then its alternates
- `ObjectReadSession : IDisposable { bool TryRead(string sha, out GitObject? obj); internal IReadOnlyList<PackFile> Packs; }` — `TryRead` returns false for an absent object and throws `InvalidDataException` for corrupt or unsupported data (a version-1 pack index among them); `GitObject(GitObjectType Type, ReadOnlyMemory<byte> Content)`; `enum GitObjectType { Commit = 1, Tree = 2, Blob = 3, Tag = 4 }`
- Used unchanged inside F1's `ObjectReadSession.cs`, which Task 4 edits (Task 4 changes none of them): `ObjectId.Verify(ReadOnlySpan<byte> id, GitObjectType type, ReadOnlySpan<byte> content)`; `PackFile.ReadHeader(long offset) → PackEntryHeader`, `PackFile.Inflate(long dataOffset, long size) → byte[]`, `PackFile.Dispose()`; `PackEntryHeader(PackEntryKind Kind, long Size, long DataOffset, long BaseOffset, byte[]? BaseId) { bool IsDelta; }`; `enum PackEntryKind { Commit = 1, Tree = 2, Blob = 3, Tag = 4, OffsetDelta = 6, ReferenceDelta = 7 }`; `DeltaBaseCache(long limit) { bool TryGet(PackFile, long, out GitObjectType, out byte[]); void Add(PackFile, long, GitObjectType, byte[]); void Clear(); }`; `DeltaApplier.Apply(ReadOnlySpan<byte> baseObject, ReadOnlySpan<byte> delta) → byte[]`; `LooseObjectReader.TryRead(string objectsDirectory, string hex) → GitObject?`
- `ObjectStoreSupport { static ObjectStoreUnsupportedReason Check(RepositoryLayout layout); internal static List<ConfigEntry> ParseConfig(string text); }`; `ConfigEntry(string Section, string? Subsection, string Key, string? Value)` (section and key lower-cased)
- `internal static class ObjectId { const int Length = 20; const int HexLength = 40; static byte[] Parse(string sha); static string ToHex(ReadOnlySpan<byte> id); }`; `internal static class ObjectDirectories { static string? ReadShared(string path); }`
- `internal sealed class PackFile { string PackPath; PackIndex Index; static PackFile? TryOpen(string indexPath); bool TryFindOffset(ReadOnlySpan<byte> id, out long offset); }`; `internal sealed class PackIndex { int Count; static PackIndex Read(string path); bool TryFindOffset(ReadOnlySpan<byte> id, out long offset); }`
- Tests: `CatFileOracle { static Task<RepositoryLayout> LayoutAsync(GitTestEnvironment environment, string path); static Task<IReadOnlyList<string>> ListAllAsync(GitTestEnvironment environment, string repository); static Task<int> AssertMatchesGitAsync(GitTestEnvironment environment, string repository, Func<string, GitObject?> read); }`; `ObjectFixtures { static Task<string> CreateEditedFileRepositoryAsync(GitTestEnvironment environment, string name, int revisions, int seed = 1); static string PackDirectory(string repository); static IReadOnlyList<string> IndexPaths(string repository); }`

**`src/Darkraise/Git/Objects/CommitObjectParser.cs`** (Task 1)
- `public sealed record ParsedCommit(string Sha, string Tree, IReadOnlyList<string> Parents, GitSignature Author, GitSignature Committer, string? Encoding, string Message)` — `Parents` as the object records them (no shallow cut); `Encoding` is the raw `encoding` header value; `Message` is the decoded text after the header's blank line
- `internal readonly record struct CommitHeader(string Tree, string[] Parents, ulong CommitDate)`
- `public static class CommitObjectParser { static ParsedCommit Parse(string sha, ReadOnlySpan<byte> content); internal static string ExtractSubject(string message); internal static CommitHeader ParseHeader(string sha, ReadOnlySpan<byte> content); internal static ulong ParseCommitDate(ReadOnlySpan<byte> rest); internal static GitSignature ParseSignature(string sha, string ident); internal static bool IsGitSpace(char c); }` — the static constructor registers `CodePagesEncodingProvider.Instance`. `Parse` throws `InvalidDataException` for a header git's `parse_commit_buffer` rejects, a missing author or committer line, or an identity whose date (with its zone) `DateTimeOffset` cannot hold, and `NotSupportedException` for an `encoding` header other than UTF-8 that is not one of the sixteen verified single-byte encodings (`ISO-8859-1`, `-2`, `-4`, `-5`, `-9`, `-13`, `-15`, `windows-1250`, `-1251`, `-1252`, `-1254`, `-1256`, `KOI8-R`, `US-ASCII`, `latin1`, `cp1252`, compared case-insensitively)

**`tests/Darkraise.Tests/Git/CrossCheck/SyntheticHistory.cs`** (Task 1)
- `internal static class SyntheticHistory { static Task ImportAsync(GitTestEnvironment environment, string repository, byte[] script); static byte[] MainLineScript(int commits); static byte[] RandomDagScript(int seed, int commits); static Task<string> CreateRandomDagAsync(GitTestEnvironment environment, string name, int seed, int commits); }` — `MainLineScript` is F0's benchmark shape (a merge every 50 commits); `CreateRandomDagAsync` leaves branches `main` and `r*`/`feature/r*`, remote refs, annotated tags `a0..`, `nested` (a tag of `a0`) and `tree-tag` (a tag of a tree), with HEAD detached on odd seeds and every commit's tree empty

**`src/Darkraise/Git/Log/Mailmap.cs`** (Task 2)
- `public sealed class Mailmap { static Mailmap Load(RepositoryLayout layout); internal static Mailmap Load(RepositoryLayout layout, string? mailmapFile); internal static Mailmap Parse(string text); internal int Count; GitSignature Apply(GitSignature signature); }` — `Load(layout)` reads the work-tree `.mailmap` (not through a symbolic link) then the `mailmap.file` named in `<common dir>/config` or `<git dir>/config.worktree`; the internal overload takes the `mailmap.file` value from the caller; relative paths resolve against the work tree (the git dir when bare); an empty map when neither file exists. `InvalidDataException` for a file git would read differently: a NUL byte, a line longer than 1022 bytes, invalid UTF-8, or an entry containing U+FFFD

**`src/Darkraise/Git/Objects/SharedFile.cs`** (Task 3)
- `internal static class SharedFile { static byte[]? ReadAll(string path); }` — whole file, `FileShare.ReadWrite | FileShare.Delete`, no byte-order-mark detection; null when absent

**`src/Darkraise/Git/Objects/ChunkTable.cs`** (Task 3)
- `internal static class ChunkTable { static Dictionary<uint, (int Offset, int Length)>? Read(byte[] data, int tableOffset, int count, int alignment); static uint Id(ReadOnlySpan<byte> name); }` — null for a malformed table

**`src/Darkraise/Git/Objects/CommitGraph.cs`** (Task 3)
- `internal sealed class CommitGraph { static CommitGraph? Load(IReadOnlyList<string> objectDirectories); int Count; int LayerCount; bool HasCorrectedCommitDates; bool TryFind(ReadOnlySpan<byte> id, out int position); string Sha(int position); string Tree(int position); ulong CommitDate(int position); ulong Generation(int position); void GetParents(int position, List<int> parents); }` — first directory with a usable graph wins, a single `info/commit-graph` before `info/commit-graphs/commit-graph-chain`; a chain keeps its valid prefix; `Generation` is the corrected commit date when every layer has `GDA2`, else the topological level; `InvalidDataException` for a parent or overflow pointer out of range

**`src/Darkraise/Git/Objects/MultiPackIndex.cs`** (Task 4)
- `internal sealed class MultiPackIndex { static MultiPackIndex? TryRead(string packDirectory); internal static MultiPackIndex? Parse(byte[] data); IReadOnlyList<string> IndexNames; int Count; string IndexName(int pack); bool TryFind(ReadOnlySpan<byte> id, out int pack, out long offset); }` — null when absent or unusable
- `ObjectReadSession` (modified): looks objects up through each directory's multi-pack-index first and opens a covered pack only when a lookup lands in it; the first miss drops the multi-pack-indexes for the rest of the session and loads every `*.idx`, exactly as before

**`src/Darkraise/Git/Objects/ShallowFile.cs`** (Task 5)
- `internal static class ShallowFile { static HashSet<string>? Read(RepositoryLayout layout); }` — `<common dir>/shallow` read as bytes, lower-case ids; null when absent, empty for an empty file; `InvalidDataException` for a line git rejects (a byte-order mark included) or would split (longer than 1022 bytes)

**`src/Darkraise/Git/Log/HistoryWalker.cs`** (Task 5)
- `internal sealed class ManagedHistoryUnavailableException(string message) : Exception`
- `internal sealed class HistoryNode(string sha, string[] parents, ulong date) { string Sha; string[] Parents; ulong Date; CommitInfo? Info { get; init; } }` — `Info` holds raw (unmapped) signatures when the walk parsed the object
- `internal static class HistoryWalker { static List<HistoryNode> Walk(ObjectReadSession session, CommitGraph? graph, HashSet<string>? shallow, IReadOnlyList<string> startObjects, CancellationToken cancellationToken); internal static List<HistoryNode> TopologicalOrder(IReadOnlyList<HistoryNode> starts, IReadOnlyDictionary<string, HistoryNode> nodes, CancellationToken cancellationToken = default); }` — starting tags peel, starting trees and blobs are skipped; a missing object throws `ManagedHistoryUnavailableException`

**`src/Darkraise/Git/Log/GitHistory.cs`** (Task 6)
- `public enum LogSource { Git, Managed }`
- `public static class GitHistory { static IAsyncEnumerable<CommitInfo> ReadAsync(GitRunner runner, RepositoryLayout layout, LogQuery query, LogSource preferred = LogSource.Managed, CancellationToken cancellationToken = default); static LogSource Resolve(RepositoryLayout layout, LogQuery query, LogSource preferred); internal const int FirstBatchSize = 500; internal const int BatchSize = 5000; internal static IAsyncEnumerable<CommitInfo> ReadManagedAsync(GitRunner runner, RepositoryLayout layout, LogQuery query, CancellationToken cancellationToken = default); internal static string? UnsupportedReason(RepositoryLayout layout, LogQuery query); internal static bool IsSupportedRevision(string revision); internal static bool IsValidRefName(string name); internal static List<string> StartObjects(RefSnapshot refs, IReadOnlyList<string> revisions); }`; `internal sealed class ManagedHistory { int Count; string ShaAt(int index); IAsyncEnumerable<CommitInfo> ReadAsync(CancellationToken cancellationToken); }`
- `Resolve` (which reads files, so callers keep it off the UI thread) is `Git` when `preferred` is `Git`, the query differs from `new LogQuery(query.Revisions, query.MaxCount)` (any filter a later plan adds), the repository is bare, `ObjectStoreSupport.Check` is not `None` or cannot read the files, or a revision is not one of `--branches`, `--remotes`, `--tags`, `HEAD`, a full `refs/...` name that passes git's `check_refname_format`, or a 40-digit object id. `ReadAsync` runs the same checks on a worker thread, then falls back to `GitLog` when preparation throws `ManagedHistoryUnavailableException`, `InvalidDataException`, `NotSupportedException`, `IOException`, `UnauthorizedAccessException` or `GitCommandException` (a missing object or ref, an unborn `HEAD`, `mailmap.blob` configured, a mailmap or shallow file git reads differently). If a batch fails with one of those after the walk, the stream continues from `git log`, skipping the commits already produced and checking each skipped commit's id against them (`InvalidDataException` when they differ, meaning the history changed). Cancellation is checked before each yielded commit. `ReadManagedAsync` throws instead of falling back. `--branches`/`--remotes`/`--tags` skip refs whose names fail `IsValidRefName`, as git does.

**`tests/Darkraise.Tests/Git/CrossCheck/CrossCheckHarness.cs`** (Task 6)
- `internal static class CrossCheckHarness { const string Format; static Task<RepositoryLayout> LayoutAsync(GitTestEnvironment, string path); static Task<LogQuery> QueryAsync(GitRunner, RepositoryLayout, IReadOnlyList<string>? revisions, int? maxCount); static Task<List<string>> GitRecordsAsync(GitRunner, RepositoryLayout, LogQuery); static Task<List<string>> ManagedRecordsAsync(GitRunner, RepositoryLayout, LogQuery); static string FormatRecord(CommitInfo commit); static string Iso(DateTimeOffset when); static Task<List<string>> AssertManagedMatchesGitAsync(GitTestEnvironment, string repository, IReadOnlyList<string>? revisions = null, int? maxCount = null); static void AssertSameRecords(IReadOnlyList<string> git, IReadOnlyList<string> managed); }` — a record is the nine fields `%H %P %aN %aE %aI %cN %cE %cI %s`, one per line; a null `revisions` means `LogQuery.AllRefs`; `ManagedRecordsAsync` uses `ReadManagedAsync`, so it never measures git

**`tests/Darkraise.Tests/Git/CrossCheck/RealRepositoryCrossCheckTests.cs`** (Task 8)
- `public sealed class CrossCheckRepositoriesFactAttribute : FactAttribute { const string Variable = "DARKRAISE_GIT_CROSSCHECK_REPOS"; }` — skips unless the variable is set; the test then requires at least one path and the managed reader for every listed repository

## Assumptions (evidence)

Evidence paths below are relative to `.superpowers/sdd/2026-10-05-darkraise-git-history-v0.1b/verification/` (git-ignored), which holds the scratch source tree, probes, logs and the plan generator.

- Git 2.53.0.windows.2 is installed (`git --version`, run 2026-10-05). git's sources for the cited lines are tag `v2.53.0` (`revision.c`, `commit.c`, `commit-graph.c`, `midx.c`, `mailmap.c`, `pretty.c`, `ident.c`, `date.c`, `ctype.c`, `refs.c`, `prio-queue.c`, `mergesort.h`), downloaded 2026-10-05.
- Plans F0 and F1 have not been executed: darkraise-framework `master` (HEAD `96bb0ad4`) holds both plans and the old `src/Darkraise/Git/Git*.cs` files (checked 2026-10-05). This plan builds on the code their plans specify. Task 1 Step 1 stops if F1 is not merged.
- Every code block in this plan was compiled and run on 2026-10-05 in a scratch project outside any repository: F1's verified tree (`.superpowers/sdd/2026-10-05-darkraise-git-objects-v0.1b/verification/final/`), plus F0's `GitRef`, `RefStore`, `NulRecordReader`, `CommitInfo`, `GitLog`, `GraphRow`, `LaneLayoutBuilder`, `GraphBenchmarkTests`, `GitLogTests` and `RefStoreTests` extracted from F0's plan text, plus this plan's files (`src/`, `tests/`). The plan's code blocks are generated from those files (`generate.py`, `plan-template.md`), not retyped, after `csharpier format` with the repository's `.csharpierrc` (`printWidth` 130). F1's plan text for `ObjectReadSession.cs` (its Task 10) equals that verified file, csharpier leaves it unchanged, and applying Task 4's six edits to it reproduces Task 4's full listing exactly (`ObjectReadSession.f1.cs`). Builds had 0 warnings with `IsAotCompatible=true`. Each cumulative task state was built and its tests run in task order (`stage.sh`, `stage.log`): the counts in each task's Run steps come from that run, and the final state passed 256 with 3 skipped (F1's 115, F0's 18 extracted tests, this plan's 123).
- **Order algorithm (the exit criterion's core).** With `--topo-order` and no commit-graph generation numbers git sets `revs->limited` (`revision.c:3109-3110`), walks the whole history (`limit_list`, `revision.c:1445`), then runs `sort_in_topological_order` in `REV_SORT_IN_GRAPH_ORDER` (`revision.c:3950-3954`, `commit.c:906-1015`): every commit's indegree is 1 plus its children in the set; the commits nobody else reaches become a LIFO stack (`prio-queue.c`: no compare function means LIFO) reversed so the first one is on top; popping a commit decrements each parent in recorded order and pushes a parent whose count reaches 1. The starting commits are first sorted by committer date with `commit_list_sort_by_date` (`revision.c:3946-3947`, `commit.c:738`), a stable merge sort (`mergesort.h`: "Take from `list` on equality"), from pending order: `--branches`, `--remotes`, `--tags` each in ref-name byte order, then explicit revisions, duplicates dropped by the `SEEN` flag (`revision.c:3922-3931`). With generation numbers git instead runs the incremental walk (`init_topo_walk`/`expand_topo_walk`, `revision.c:3783-3910`), which pushes the same parents at the same moments because a commit's indegree is complete once the indegree walk passes its generation. Probe 2026-10-05 (`probe_order.py`; seeds 0-39 printed `mismatches: 0` to the console, seeds 40-239 are in `probe_order_40_240.log`): 240 random fast-import DAGs of 30-300 commits with tied dates, backwards dates, octopus merges, extra roots, 2-12 branches/remotes/tags and detached HEADs, each checked with `--branches --remotes --tags HEAD`, `HEAD` and `refs/heads/main HEAD --tags`; the Python model of the algorithm above equalled `git log --topo-order` with `core.commitGraph=false` and with a fresh commit-graph in all 720 cases. `HistoryWalker.TopologicalOrder` implements that model; because both git paths produce it, the walker computes the whole order from parents and dates and never needs generation numbers to decide it.
- Starting objects: `--tags` and explicit revisions naming a tag of a tree or blob are skipped without output or error (`git log --tags`, `git log refs/tags/treetag --` exit 0; probe 2026-10-05; `revision.c:381-466`); tags peel through chains; a parent that is not a commit, or any missing object, makes git die, so the managed path falls back and git reports it. A loose ref whose name fails `check_refname_format` is skipped by git's ref iteration, and by `AddRefs` (cross-check `A_ref_with_an_invalid_name_is_ignored_like_git`).
- Explicit revisions: git resolves a short name through `ref_rev_parse_rules` starting with the bare name (`refs.c:638-646`, `refs.c:820-853`), which consults root refs and files in the git dir; the managed path accepts only `HEAD`, full `refs/...` names that pass `check_refname_format`'s rules, 40-digit ids and the three ref-set options, and sends everything else to git.
- Parents and sort date: `parse_commit_buffer` (`commit.c:464-541`) reads consecutive `parent` lines right after `tree`, and `parse_commit_date` (`commit.c:107-170`) takes the digits after the last `>` of a `committer` line that directly follows the `author` line, else 0. A shallow boundary commit (`<common dir>/shallow`, `rev-parse --git-path shallow` from a linked worktree points there, probe 2026-10-05) is a graft with no parents (`commit.c:500-506`), and git does not load any commit-graph in a shallow repository (`commit-graph.c:223-242`). git reads `shallow` and `.mailmap` with `fgets` into a 1024-byte buffer (`shallow.c:87-91`, `mailmap.c:145-170`), so lines longer than 1022 bytes are refused here and the history goes to git.
- Printed fields: `%aN`/`%aE` use the **last** `author`/`committer` header line (`pretty.c:916-940`), split by `split_ident_line` (`ident.c:275-350`), mailmapped (`pretty.c:807-808`); `%aI` prints `Z` for a zero zone and `±hh:mm` otherwise (`date.c:346-358`; `-0000` prints `Z`, probe 2026-10-05), and a date beyond `time_t` prints as the epoch in UTC (`pretty.c:443-460`); `%s` skips leading blank lines and joins the first paragraph's lines with spaces, each stripped of trailing whitespace (`pretty.c:625-646`, `977-999`); git's `isspace` is space, tab, LF and CR only (`ctype.c`). A zone with 60+ minutes or beyond ±14:00, or a local time past year 9999, also breaks F0's `GitLog` (`DateTimeOffset.Parse`), so the parser rejects them with `InvalidDataException`.
- Encodings: git re-encodes the whole commit to UTF-8 when the `encoding` header names another encoding and shows the raw bytes when that fails (`pretty.c:709-776`). A first probe (2026-10-05, fast-import's `encoding` command) showed git converting `ISO-8859-1` and `Shift_JIS` and showing raw bytes for an unknown name, invalid UTF-8 under `UTF-8`, and byte 0x81 under `windows-1252`; .NET maps that byte to a C1 control, so a C1 control from a 1250-1258 code page counts as a failed conversion. The exhaustive probe (`EncodingProbeTests.cs.txt`, `encoding-probe.log`, 2026-10-05) compared the parser with `git log %s` for every byte value except NUL and LF in 23 single-byte encodings: 16 matched on all 254 bytes and are the parser's allowlist; ISO-8859-3, ISO-8859-7, windows-1253, -1255, -1257, -1258 and KOI8-U differed and, like every multi-byte encoding (a sampled probe found differences in GBK, GB2312, Big5, CP932, CP936 and UTF-16), are refused with `NotSupportedException`, so those commits are read through git. Single-byte decoding is per byte, so agreement on every byte is agreement on every message.
- Mailmap (`mailmap.c`): entries keyed by commit email, refined by commit name, both compared with `strcasecmp` (ASCII-only folding); a later line replaces an earlier one for the same key; the first address must be non-empty and the second may be `<>`; only lines starting with `#` are comments; `read_mailmap` reads the work-tree `.mailmap` (not through a symlink), then `mailmap.blob` (defaulting to `HEAD:.mailmap` in a bare repository), then `mailmap.file`. `git check-mailmap` is the oracle in Task 2 (all contacts match, 2026-10-05). git compares bytes; this reader compares strings, which agree except where a byte sequence is not valid UTF-8, so a mailmap with invalid UTF-8, a NUL, an over-long line or a U+FFFD entry is refused. An identity that was invalid UTF-8 then holds U+FFFD and can match no entry, as in git. `GitHistory` asks git for `mailmap.file` and `mailmap.blob` (`git config -z --type=path --get-regexp`) so global and included config count, falls back when a blob is set, and resolves to git for bare repositories.
- Commit-graph (`commit-graph.c`): signature `CGPH`, version 1, hash version 1, chunks `OIDF`/`OIDL`/`CDAT` required, `EDGE`, `BASE`, `GDA2`, `GDO2` optional (`commit-graph.c:44-67`, `383-514`). git 2.53 reads generation data only from `GDA2`/`GDO2` (`commit-graph.c:48-49`, `497-507`); the scope's `GDAT`/`GDOV` are older IDs git no longer reads, so this reader ignores them too. `CDAT` holds the tree, two parent words (`0x70000000` none, high bit means an `EDGE` list ending at a word with the high bit set) and 34 date bits (`commit-graph.c:879-982`). A chain lists layers base first; each layer above the base must list every lower layer's hash in `BASE`, and a missing or mismatched layer ends the chain with the valid prefix still used (`commit-graph.c:570-675`). Probe 2026-10-05: `commit-graph write --reachable --split=no-merge` three times gives three layers (header byte 7 = 0, 1, 2) with `GDA2` in each. The trailing checksum is not verified, as git does not verify it on load.
- Multi-pack-index (`midx.c:102-227`, `midx.h:13-31`): `MIDX`, version 1, hash version 1, byte 7 the base count (0 for a single file), chunks `PNAM` (sorted, NUL-terminated `.idx` names), `OIDF`, `OIDL`, `OOFF` (pack id, offset, high bit selects `LOFF`), 4-byte chunk alignment. Large offsets need packs above 2 GiB, so Task 4 tests them with a hand-built file. `git -c pack.indexVersion=1 repack` writes an index git reads and F1 rejects; Task 6 uses it to force a batch to fail after a successful walk.
- Performance (`evidence.log`, 2026-10-05T23:24+07:00, 50,000 commits from `MainLineScript`, warm): Debug, managed with a commit-graph: first 500 rows 131 ms, full graph 1,394 ms; without one 851 ms and 885 ms; `git log` with a commit-graph 44 ms and 354 ms. Release: 92 ms and 807 ms with a graph, 718 ms and 740 ms without. An earlier run that evening measured 139 ms / 1,287 ms (Debug) and 111 ms / 1,065 ms (Release) with a graph, so timings on this machine vary by about 50%. Profiling put about half the managed time in F1's per-object inflate and SHA-1 check (`ObjectReadSession.TryRead`) and 100-200 ms in parsing. The managed path is 2-4 times slower than `git log`; that is reported, not tuned in this plan.
- Real repositories (`evidence.log`, same run, isolated config plus `safe.directory=*`): darkraise-framework 2,966 commits (managed 170 ms, git 75 ms), sourcegit 6,008 (141 ms, 96 ms), sourced 9 (33 ms, 37 ms); managed equals git exactly in all three.
- Mutation checks (`mutations.log`, 2026-10-05): each of these makes a test fail: not reversing the starting stack; not sorting the starting commits by date; Unicode instead of ASCII case folding in the mailmap; the first instead of the last author line; dropping the Windows code-page rule; bypassing the encoding allowlist; not cutting shallow parents; reading only two parents from the commit-graph; ignoring the multi-pack-index; one session for every batch; using the commit-graph in a shallow repository; trailing whitespace kept in subjects; ignoring `mailmap.file` from git's config; no continuation from git after a failed batch; keeping refs with invalid names; no cancellation check before a yield.
- `LogQuery` filters: plan F3 adds init-only properties to `LogQuery`. `UnsupportedReason` compares the query with `new LogQuery(query.Revisions, query.MaxCount)`, so any non-default filter value sends the query to git until the walker implements it. The Sourced contracts file does not say F3 must update `GitHistory`; this is raised as a contract clarification in the planner's report.
- Plan review round 1 (Codex `gpt-6-astra / xhigh`, `plan-review-round-1.json` in this plan's workspace) scored executability 15, coherence 16, coverage 16, assumptions 16 with 2 Critical and 12 Important findings. Both Criticals are fixed: batch failures after the walk now continue from `git log` without repeats (Task 6, two version-1-index tests), and encodings not proven identical to iconv are refused instead of guessed (Task 1, Task 7). The Importants are fixed in place (byte-exact mailmap and shallow reads, cancellation before each yield and in the sort, support checks off the caller's thread, full ref-name rules, the benchmark and real-repository test pinned to the managed path, bounded commands, the consumed F0/F1 contracts, the combined date range, saved evidence), except one, rejected with this reason: asserting the 500 ms first-screen bar without a commit-graph. Without a graph the topological order needs the parents of every reachable commit before the first row, and for the managed reader that means inflating all 50,000 commit objects (718-851 ms here); no reordering changes that, and git's own `--topo-order` buffers the whole walk without a graph too (spec 6.1 "Log ordering"). Task 9 asserts both bars with a commit-graph, as F0's Task 13 did, and records the no-graph numbers; the planner's report raises the gap to the owner as a spec clarification.
- `plan-lint` may warn that the Execution line disputes the majority rule (1 of 10 tasks is heavy); the subagent mode follows the repository's standing rule quoted on the Execution line, as plans F0 and F1 do.

## Task index

1. Commit object parser
2. Mailmap
3. Commit-graph reader
4. Multi-pack-index lookup in the read session
5. History walker
6. GitHistory and the cross-check harness
7. Cross-check: topologies, random histories and identities
8. Cross-check: storage formats, scale and real repositories
9. Managed graph benchmark
10. Documentation and final verification

---

### Task 1: Commit object parser

**Files:**
- Create: `src/Darkraise/Git/Objects/CommitObjectParser.cs`
- Create: `tests/Darkraise.Tests/Git/CrossCheck/SyntheticHistory.cs`
- Test: `tests/Darkraise.Tests/Git/CommitObjectParserTests.cs`

**Interfaces:**
- Consumes: `GitSignature` (F0); `GitInvocation`, `GitTestEnvironment` (F0); `ObjectId` (F1)
- Produces: `ParsedCommit`, `CommitHeader`, `CommitObjectParser`, `SyntheticHistory` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Confirm F1 is merged and create the branch**

Run this as one Bash call. Each check exits before the branch is created:

```bash
cd D:/Repositories/Personal/darkraise-framework || exit 1
test -z "$(git status --porcelain)" || { echo "STOP: the working tree is not clean"; exit 1; }
git switch -q master || exit 1
test -f src/Darkraise/Git/Objects/ObjectReadSession.cs && test -f tests/Darkraise.Tests/Git/CatFileOracle.cs \
  && test -f src/Darkraise/Git/Log/GitLog.cs || { echo "STOP: F0's or F1's code is not on master"; exit 1; }
for branch in feat/git-engine-v0.1a feat/git-objects-v0.1b; do
  if git rev-parse -q --verify "$branch" >/dev/null; then
    git merge-base --is-ancestor "$branch" master || { echo "STOP: $branch is not merged into master"; exit 1; }
  fi
done
git switch -c feat/git-history-v0.1b master && echo "READY"
```

Expected: `READY`. Any `STOP:` line means stop and report it: the repository's standing rule forbids cutting a branch off a stale `master`.

- [ ] **Step 2: Record the test-suite baseline**

Run the full suite on the untouched starting commit and keep its log (`.superpowers/` is git-ignored). Run it as a background task and wait for it to finish before Step 3: a test file added mid-run breaks the baseline build, and parallel `tools/test.sh` runs kill each other's test hosts.

```bash
mkdir -p .superpowers/sdd/2026-10-05-darkraise-git-history-v0.1b
tools/test.sh > .superpowers/sdd/2026-10-05-darkraise-git-history-v0.1b/baseline-test.log 2>&1
tail -5 .superpowers/sdd/2026-10-05-darkraise-git-history-v0.1b/baseline-test.log
```

Expected: the log ends with the test summary. Any failures listed there are pre-existing; Task 10 compares against this file.

- [ ] **Step 3: Add the synthetic history helper**

The cross-check corpus and several unit tests build repositories through `git fast-import`. Create `tests/Darkraise.Tests/Git/CrossCheck/SyntheticHistory.cs`:

```csharp
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git.CrossCheck;

internal static class SyntheticHistory
{
    private static readonly string[] Zones = ["+0000", "-0000", "-0500", "+0530", "+0700", "+1400", "-1200"];

    private static readonly string[] Subjects =
    [
        "c{0}",
        "\n\nsubject {0} after blank lines\nwrapped second line  \n\nbody text",
        "line one {0}\r\nline two\r\n\r\nbody",
        "  indented {0}\t \nnext\n",
        "Thêm tiếng Việt {0} ✓",
    ];

    public static async Task ImportAsync(GitTestEnvironment environment, string repository, byte[] script)
    {
        var result = await environment.Runner.RunAsync(
            new GitInvocation(repository, ["fast-import", "--quiet"]) { IsRead = false, StandardInput = script }
        );
        Assert.True(result.Success, result.StandardError);
    }

    // The F0 benchmark's shape: one main line with a two-parent merge every 50 commits.
    public static byte[] MainLineScript(int commits)
    {
        var script = new StringBuilder();
        for (var i = 1; i <= commits; i++)
        {
            script.Append($"commit refs/heads/main\nmark :{i}\n");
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

    // Each commit is written to a scratch ref with explicit parents, so any DAG shape is possible: about a
    // third of the dates collide within a few seconds, a tenth run backwards (clock skew), 4% of commits are
    // extra roots, and merges have up to four parents. Branches, remote refs and tags land on random commits.
    public static byte[] RandomDagScript(int seed, int commits)
    {
        var random = new Random(seed);
        var script = new StringBuilder();
        for (var i = 1; i <= commits; i++)
        {
            script.Append("reset refs/heads/scratch\n");
            script.Append($"commit refs/heads/scratch\nmark :{i}\n");
            var mode = random.NextDouble();
            var time =
                mode < 0.3 ? 1_700_000_000 + random.Next(0, 4)
                : mode < 0.4 ? 1_700_000_000 - random.Next(0, 1000)
                : 1_700_000_000 + i * 10 + random.Next(0, 31);
            var zone = Zones[random.Next(Zones.Length)];
            script.Append($"author Author {i % 7} <author{i % 5}@example.invalid> {time - random.Next(0, 5000)} {zone}\n");
            script.Append($"committer Committer {i % 3} <committer@example.invalid> {time} {zone}\n");
            var message = string.Format(Subjects[random.Next(Subjects.Length)], i);
            script.Append($"data {Encoding.UTF8.GetByteCount(message)}\n{message}\n");

            if (i > 1 && random.NextDouble() > 0.04)
            {
                var parentCount = random.NextDouble() switch
                {
                    < 0.70 => 1,
                    < 0.92 => 2,
                    < 0.98 => 3,
                    _ => 4,
                };
                var parents = new List<int>();
                int[] reach = [1, 2, 5, 20, i];
                for (var p = 0; p < parentCount; p++)
                {
                    var low = Math.Max(1, i - reach[random.Next(reach.Length)]);
                    var parent = random.Next(low, i);
                    if (!parents.Contains(parent))
                        parents.Add(parent);
                }
                script.Append($"from :{parents[0]}\n");
                foreach (var parent in parents.Skip(1))
                    script.Append($"merge :{parent}\n");
            }
            script.Append('\n');
        }

        string[] kinds = ["refs/heads/", "refs/remotes/origin/", "refs/tags/", "refs/heads/feature/"];
        var refCount = random.Next(2, 13);
        for (var j = 0; j < refCount; j++)
            script.Append($"reset {kinds[random.Next(kinds.Length)]}r{j}\nfrom :{random.Next(1, commits + 1)}\n\n");
        script.Append($"reset refs/heads/main\nfrom :{random.Next(1, commits + 1)}\n\n");
        var tagCount = random.Next(1, 4);
        for (var j = 0; j < tagCount; j++)
        {
            script.Append($"tag a{j}\nfrom :{random.Next(1, commits + 1)}\n");
            script.Append("tagger Tagger <tagger@example.invalid> 1700000000 +0000\ndata 3\nhi\n\n");
        }
        return Encoding.UTF8.GetBytes(script.ToString());
    }

    // A random DAG plus the start objects git must skip or peel: a tag of a tag, a tag of a tree, and on odd
    // seeds a detached HEAD.
    public static async Task<string> CreateRandomDagAsync(GitTestEnvironment environment, string name, int seed, int commits)
    {
        var repository = await environment.InitRepositoryAsync(name);
        await ImportAsync(environment, repository, RandomDagScript(seed, commits));
        await environment.GitAsync(repository, "update-ref", "-d", "refs/heads/scratch");
        await environment.GitAsync(repository, "tag", "-a", "nested", "-m", "nested", "a0");
        await environment.GitAsync(repository, "tag", "tree-tag", "main^{tree}");
        if (seed % 2 == 1)
        {
            var all = (await environment.GitAsync(repository, "rev-list", "--all")).Split('\n');
            await environment.GitAsync(repository, "update-ref", "--no-deref", "HEAD", all[seed % all.Length]);
        }
        return repository;
    }
}
```

- [ ] **Step 4: Write the failing test**

Create `tests/Darkraise.Tests/Git/CommitObjectParserTests.cs`:

```csharp
using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Objects;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

public sealed class CommitObjectParserTests : IDisposable
{
    private const string Tree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";
    private const string ParentA = "1111111111111111111111111111111111111111";
    private const string ParentB = "2222222222222222222222222222222222222222";

    private readonly GitTestEnvironment _environment = new();

    private static byte[] Commit(string headerTail, string message) =>
        Encoding.UTF8.GetBytes($"tree {Tree}\n{headerTail}\n{message}");

    // git's %aI: strict ISO 8601, with Z for a zero offset.
    private static string Iso(DateTimeOffset when) =>
        when.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)
        + (when.Offset == TimeSpan.Zero ? "Z" : when.ToString("zzz", CultureInfo.InvariantCulture));

    [Fact]
    public void Parse_reads_every_field()
    {
        var content = Commit(
            $"parent {ParentA}\nparent {ParentB}\nauthor Ada Lovelace <ada@example.invalid> 1700000000 +0530\n"
                + "committer Grace <grace@example.invalid> 1700000100 -0000\n",
            "Subject line\n\nBody\n"
        );

        var commit = CommitObjectParser.Parse("abc", content);

        Assert.Equal("abc", commit.Sha);
        Assert.Equal(Tree, commit.Tree);
        Assert.Equal(new[] { ParentA, ParentB }, commit.Parents);
        Assert.Equal("Ada Lovelace", commit.Author.Name);
        Assert.Equal("ada@example.invalid", commit.Author.Email);
        Assert.Equal(new DateTimeOffset(2023, 11, 15, 3, 43, 20, TimeSpan.FromMinutes(330)), commit.Author.When);
        Assert.Equal(TimeSpan.FromMinutes(330), commit.Author.When.Offset);
        Assert.Equal(TimeSpan.Zero, commit.Committer.When.Offset);
        Assert.Equal(1_700_000_100, commit.Committer.When.ToUnixTimeSeconds());
        Assert.Null(commit.Encoding);
        Assert.Equal("Subject line\n\nBody\n", commit.Message);
    }

    [Theory]
    [InlineData("one line", "one line")]
    [InlineData("first\nsecond\n\nbody", "first second")]
    [InlineData("\n\n  indented  \nnext\t\n\nbody", "  indented next")]
    [InlineData("crlf one\r\ncrlf two\r\n\r\nbody", "crlf one crlf two")]
    [InlineData(" \t\n\n", "")]
    [InlineData("", "")]
    [InlineData("title\n \nnot subject", "title")]
    public void ExtractSubject_joins_the_first_paragraph_like_git(string message, string subject)
    {
        Assert.Equal(subject, CommitObjectParser.ExtractSubject(message));
    }

    [Fact]
    public void The_last_author_and_committer_lines_win_and_a_nul_ends_the_text()
    {
        var content = Commit(
            "author First <first@example.invalid> 1 +0000\ncommitter C <c@example.invalid> 2 +0000\n"
                + "author Second <second@example.invalid> 3 +0100\n",
            "kept\0dropped"
        );

        var commit = CommitObjectParser.Parse("abc", content);

        Assert.Equal("Second", commit.Author.Name);
        Assert.Equal(3, commit.Author.When.ToUnixTimeSeconds());
        Assert.Equal("kept", commit.Message);
    }

    [Theory]
    [InlineData("  Spaced Name  <e@x> 5 +0000", "  Spaced Name", "e@x")]
    [InlineData("<only@x> 5 +0000", "", "only@x")]
    [InlineData("Broken <a>b> 5 +0000", "Broken", "a")]
    public void Identities_split_like_git(string ident, string name, string email)
    {
        var signature = CommitObjectParser.ParseSignature("abc", ident);

        Assert.Equal((name, email), (signature.Name, signature.Email));
        Assert.Equal(5, signature.When.ToUnixTimeSeconds());
    }

    [Theory]
    [InlineData("No Date <e@x>")]
    [InlineData("No Zone <e@x> 5")]
    [InlineData("No Mail 5 +0000")]
    [InlineData("Far Zone <e@x> 5 +1500")]
    [InlineData("Bad Minutes <e@x> 5 +0060")]
    [InlineData("Year Ten Thousand <e@x> 253402300800 +0000")]
    [InlineData("Late Zone <e@x> 253402300799 +1400")]
    public void Identities_git_cannot_show_as_iso_dates_are_rejected(string ident)
    {
        Assert.Throws<InvalidDataException>(() => CommitObjectParser.ParseSignature("abc", ident));
    }

    [Fact]
    public void A_date_beyond_time_t_shows_as_the_epoch_like_git()
    {
        var signature = CommitObjectParser.ParseSignature("abc", "Big <e@x> 99999999999999999999 +0700");

        Assert.Equal(DateTimeOffset.UnixEpoch, signature.When);
        Assert.Equal(TimeSpan.Zero, signature.When.Offset);
    }

    [Theory]
    [InlineData("author A <a@x> 10 +0000\ncommitter C <c@x> 1700000000 +0100\n", 1_700_000_000UL)]
    [InlineData("author A <a@x> 10 +0000\ncommitter C <c@x> 123abc\n", 123UL)]
    [InlineData("committer C <c@x> 1700000000 +0100\nauthor A <a@x> 10 +0000\n", 0UL)]
    [InlineData("author A <a@x> 10 +0000\nencoding x\ncommitter C <c@x> 5 +0000\n", 0UL)]
    [InlineData("author A <a@x> 10 +0000\ncommitter C <c@x> none\n", 0UL)]
    [InlineData("author A <a@x> 10 +0000\ncommitter C <c@x> -5 +0000\n", ulong.MaxValue - 4)]
    public void The_sort_date_follows_parse_commit_date(string header, ulong expected)
    {
        var parsed = CommitObjectParser.ParseHeader("abc", Commit(header, "m"));

        Assert.Equal(expected, parsed.CommitDate);
    }

    [Theory]
    [InlineData("tree 4b825dc642cb6eb9a060e54bf8d69288fbee4904")]
    [InlineData("tree 4b825dc642cb6eb9a060e54bf8d69288fbee490Z\nauthor A <a@x> 1 +0000\n")]
    [InlineData("parent 1111111111111111111111111111111111111111\n")]
    [InlineData(
        "tree 4b825dc642cb6eb9a060e54bf8d69288fbee4904\nparent 11111111111111111111111111111111111111\nauthor A <a@x> 1 +0000\n"
    )]
    public void Bogus_headers_are_rejected(string content)
    {
        Assert.Throws<InvalidDataException>(() => CommitObjectParser.ParseHeader("abc", Encoding.UTF8.GetBytes(content)));
    }

    [Fact]
    public void Encoding_headers_decode_through_the_code_pages()
    {
        var latin1 = Encoding.Latin1;
        byte[] content =
        [
            .. Encoding.ASCII.GetBytes($"tree {Tree}\nauthor "),
            .. latin1.GetBytes("José <j@x> 1 +0000\ncommitter José <j@x> 1 +0000\nencoding ISO-8859-1\n\nCafé"),
        ];
        byte[] undefined =
        [
            .. Encoding.ASCII.GetBytes(
                $"tree {Tree}\nauthor W <w@x> 1 +0000\ncommitter W <w@x> 1 +0000\nencoding windows-1252\n\nbad "
            ),
            0x81,
        ];

        var commit = CommitObjectParser.Parse("abc", content);
        var raw = CommitObjectParser.Parse("abc", undefined);

        Assert.Equal("ISO-8859-1", commit.Encoding);
        Assert.Equal("José", commit.Author.Name);
        Assert.Equal("Café", commit.Message);
        Assert.Equal("bad �", raw.Message);
    }

    [Theory]
    [InlineData("ISO-8859-7")]
    [InlineData("Shift_JIS")]
    [InlineData("x-darkraise-unknown")]
    public void Encodings_not_verified_against_git_are_refused(string encoding)
    {
        var content = Encoding.ASCII.GetBytes(
            $"tree {Tree}\nauthor A <a@x> 1 +0000\ncommitter A <a@x> 1 +0000\nencoding {encoding}\n\nplain"
        );

        Assert.Throws<NotSupportedException>(() => CommitObjectParser.Parse("abc", content));
    }

    [Fact]
    public async Task Every_commit_of_a_random_history_parses_as_git_shows_it()
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "dag", seed: 7, commits: 60);
        const string format = "%H%n%T%n%P%n%an%n%ae%n%aI%n%cn%n%ce%n%cI%n%s";
        var shown = (await _environment.GitAsync(repository, "log", "-z", "--format=" + format, "--all")).Split(
            '\0',
            StringSplitOptions.RemoveEmptyEntries
        );
        Assert.True(shown.Length >= 30, $"only {shown.Length} commits are reachable");

        foreach (var record in shown)
        {
            var sha = record[..40];
            var raw = await _environment.Runner.RunAsync(new GitInvocation(repository, ["cat-file", "commit", sha]));
            var commit = CommitObjectParser.Parse(sha, raw.StandardOutput);
            var actual = string.Join(
                '\n',
                commit.Sha,
                commit.Tree,
                string.Join(' ', commit.Parents),
                commit.Author.Name,
                commit.Author.Email,
                Iso(commit.Author.When),
                commit.Committer.Name,
                commit.Committer.Email,
                Iso(commit.Committer.When),
                CommitObjectParser.ExtractSubject(commit.Message)
            );
            Assert.Equal(record, actual);
        }
    }

    public void Dispose() => _environment.Dispose();
}
```

`Every_commit_of_a_random_history_parses_as_git_shows_it` is the oracle: for each commit git prints the raw fields (`%an`, not `%aN`: no mailmap here) and the parser must reproduce them from `git cat-file commit` bytes.

- [ ] **Step 5: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.CommitObjectParserTests`
Expected: build fails with CS0103 (`CommitObjectParser` does not exist in the current context).

- [ ] **Step 6: Write the implementation**

Create `src/Darkraise/Git/Objects/CommitObjectParser.cs`:

```csharp
using System.Text;
using Darkraise.Git.Log;

namespace Darkraise.Git.Objects;

public sealed record ParsedCommit(
    string Sha,
    string Tree,
    IReadOnlyList<string> Parents,
    GitSignature Author,
    GitSignature Committer,
    string? Encoding,
    string Message
);

// Tree, parents and the date git sorts by, read the way git's parse_commit_buffer reads them.
internal readonly record struct CommitHeader(string Tree, string[] Parents, ulong CommitDate);

public static class CommitObjectParser
{
    private const int TreeLineLength = 46;
    private const int ParentLineLength = 48;
    private const long MaxUnixSeconds = 253_402_300_799;
    private const int MaxOffsetMinutes = 14 * 60;

    // Single-byte encodings whose .NET decoding matched git's iconv for every byte value (probe, git 2.53.0).
    // Any other declared encoding throws NotSupportedException, so callers read the commit through git.
    private static readonly HashSet<string> VerifiedEncodings = new(StringComparer.OrdinalIgnoreCase)
    {
        "ISO-8859-1",
        "ISO-8859-2",
        "ISO-8859-4",
        "ISO-8859-5",
        "ISO-8859-9",
        "ISO-8859-13",
        "ISO-8859-15",
        "windows-1250",
        "windows-1251",
        "windows-1252",
        "windows-1254",
        "windows-1256",
        "KOI8-R",
        "US-ASCII",
        "latin1",
        "cp1252",
    };

    static CommitObjectParser()
    {
        // Commit encodings such as ISO-8859-1 or Shift_JIS need the code-page encodings; the provider is in-box.
        System.Text.Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static ParsedCommit Parse(string sha, ReadOnlySpan<byte> content)
    {
        ArgumentNullException.ThrowIfNull(sha);

        var header = ParseHeader(sha, content);
        var encodingName = FindHeader(content, "encoding"u8);
        var text = Decode(sha, content, encodingName);

        string? author = null;
        string? committer = null;
        var position = 0;
        while (position < text.Length)
        {
            var end = text.IndexOf('\n', position);
            if (end < 0)
                end = text.Length;
            if (end == position)
                break;

            var line = text.AsSpan(position, end - position);
            // git's pretty printer keeps the last author and committer lines it sees.
            if (line.StartsWith("author ", StringComparison.Ordinal))
                author = line[7..].ToString();
            else if (line.StartsWith("committer ", StringComparison.Ordinal))
                committer = line[10..].ToString();
            position = end + 1;
        }

        if (author is null || committer is null)
            throw new InvalidDataException($"Commit {sha} has no author or committer line.");
        var message = position < text.Length ? text[(position + 1)..] : string.Empty;

        return new ParsedCommit(
            sha,
            header.Tree,
            header.Parents,
            ParseSignature(sha, author),
            ParseSignature(sha, committer),
            encodingName,
            message
        );
    }

    // git's %s: skip leading blank lines, then join the first paragraph's lines with single spaces,
    // each line stripped of trailing whitespace.
    internal static string ExtractSubject(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var position = 0;
        while (NextLine(message, position, out var length, out var trimmed) && trimmed == 0)
            position += length;

        var subject = new StringBuilder();
        while (NextLine(message, position, out var length, out var trimmed) && trimmed > 0)
        {
            if (subject.Length > 0)
                subject.Append(' ');
            subject.Append(message, position, trimmed);
            position += length;
        }
        return subject.ToString();
    }

    internal static CommitHeader ParseHeader(string sha, ReadOnlySpan<byte> content)
    {
        if (content.Length <= TreeLineLength || !content.StartsWith("tree "u8) || content[TreeLineLength - 1] != (byte)'\n')
            throw new InvalidDataException($"Commit {sha} is not a commit object.");

        var tree = ReadHex(sha, content.Slice(5, ObjectId.HexLength));
        var position = TreeLineLength;
        var parents = new List<string>(2);
        while (position + ParentLineLength - 1 < content.Length && content[position..].StartsWith("parent "u8))
        {
            if (content.Length <= position + ParentLineLength || content[position + ParentLineLength - 1] != (byte)'\n')
                throw new InvalidDataException($"Commit {sha} has a malformed parent line.");
            parents.Add(ReadHex(sha, content.Slice(position + 7, ObjectId.HexLength)));
            position += ParentLineLength;
        }

        return new CommitHeader(tree, [.. parents], ParseCommitDate(content[position..]));
    }

    // git's parse_commit_date: the number after the last '>' of a committer line that directly follows the
    // author line; 0 when the header does not have that shape.
    internal static ulong ParseCommitDate(ReadOnlySpan<byte> rest)
    {
        if (rest.Length <= 6 || !rest.StartsWith("author"u8))
            return 0;
        var authorEnd = rest.IndexOf((byte)'\n');
        if (authorEnd < 0)
            return 0;
        var line = rest[(authorEnd + 1)..];
        if (line.Length <= 9 || !line.StartsWith("committer"u8))
            return 0;
        var eol = line.IndexOf((byte)'\n');
        if (eol < 0)
            return 0;
        line = line[..eol];
        var greater = line.LastIndexOf((byte)'>');
        if (greater < 0)
            return 0;

        var position = greater + 1;
        while (position < line.Length && IsGitSpace((char)line[position]))
            position++;
        if (position >= line.Length || !(char.IsAsciiDigit((char)line[position]) || line[position] == (byte)'-'))
            return 0;

        var negative = line[position] == (byte)'-';
        if (negative)
            position++;
        var value = ParseUnsigned(line[position..], out var overflow);
        if (overflow)
            return ulong.MaxValue;
        return negative ? unchecked(0UL - value) : value;
    }

    internal static GitSignature ParseSignature(string sha, string ident)
    {
        var less = ident.IndexOf('<');
        var greater = less < 0 ? -1 : ident.IndexOf('>', less + 1);
        if (greater < 0)
            throw new InvalidDataException($"Commit {sha} has a malformed identity '{ident}'.");

        var nameEnd = less;
        while (nameEnd > 0 && IsGitSpace(ident[nameEnd - 1]))
            nameEnd--;
        var name = ident[..nameEnd];
        var email = ident[(less + 1)..greater];

        var position = ident.LastIndexOf('>') + 1;
        while (position < ident.Length && IsGitSpace(ident[position]))
            position++;
        var dateStart = position;
        while (position < ident.Length && char.IsAsciiDigit(ident[position]))
            position++;
        var dateEnd = position;
        while (position < ident.Length && IsGitSpace(ident[position]))
            position++;
        if (dateEnd == dateStart || position >= ident.Length || ident[position] is not ('+' or '-'))
            throw new InvalidDataException($"Commit {sha} has an identity without a date: '{ident}'.");
        var sign = ident[position] == '-' ? -1 : 1;
        var tzStart = ++position;
        while (position < ident.Length && char.IsAsciiDigit(ident[position]))
            position++;
        if (position == tzStart)
            throw new InvalidDataException($"Commit {sha} has an identity without a time zone: '{ident}'.");

        // git's show_ident_date: a date beyond time_t shows as the epoch in UTC, and a zone beyond int as UTC.
        var seconds = ParseUnsigned(Encoding.ASCII.GetBytes(ident[dateStart..dateEnd]), out var overflow);
        ulong zone = 0;
        if (overflow || seconds > long.MaxValue)
        {
            seconds = 0;
        }
        else
        {
            zone = ParseUnsigned(Encoding.ASCII.GetBytes(ident[tzStart..position]), out var zoneOverflow);
            if (zoneOverflow || zone >= (sign > 0 ? int.MaxValue : 2_147_483_648UL))
                zone = 0;
        }
        if (seconds > MaxUnixSeconds)
            throw new InvalidDataException($"Commit {sha} has a date past year 9999: '{ident}'.");

        var hours = zone / 100;
        var minutes = zone % 100;
        if (minutes >= 60 || hours * 60 + minutes > MaxOffsetMinutes)
            throw new InvalidDataException($"Commit {sha} has a time zone outside ±14:00: '{ident}'.");

        var offset = TimeSpan.FromMinutes(sign * (int)(hours * 60 + minutes));
        var local = (long)seconds + (long)offset.TotalSeconds;
        if (local > MaxUnixSeconds)
            throw new InvalidDataException($"Commit {sha} has a local time past year 9999: '{ident}'.");
        var when = DateTimeOffset.FromUnixTimeSeconds((long)seconds).ToOffset(offset);
        return new GitSignature(name, email, when);
    }

    // git re-encodes the whole commit to UTF-8 when its encoding header names another encoding, and shows
    // the raw bytes when that conversion fails; the raw bytes are then read as UTF-8 like any git output.
    private static string Decode(string sha, ReadOnlySpan<byte> content, string? encodingName)
    {
        var nul = content.IndexOf((byte)0);
        if (nul >= 0)
            content = content[..nul];

        if (encodingName is not null && !IsUtf8Name(encodingName))
        {
            if (!VerifiedEncodings.Contains(encodingName))
            {
                throw new NotSupportedException(
                    $"Commit {sha} declares encoding '{encodingName}', which is not verified to decode as git's iconv does."
                );
            }

            var encoding = System.Text.Encoding.GetEncoding(
                encodingName,
                EncoderFallback.ExceptionFallback,
                DecoderFallback.ExceptionFallback
            );
            try
            {
                var decoded = encoding.GetString(content);
                if (!HasUndefinedWindowsByte(encoding, decoded))
                    return decoded;
            }
            catch (DecoderFallbackException)
            {
                // Not valid in the declared encoding: git falls back to the raw bytes.
            }
        }

        return System.Text.Encoding.UTF8.GetString(content);
    }

    // .NET maps the bytes the Windows code pages leave undefined (0x81 in windows-1252, for one) to C1
    // controls, where iconv rejects them; every defined byte of those code pages decodes to something else.
    private static bool HasUndefinedWindowsByte(System.Text.Encoding encoding, string decoded) =>
        encoding.CodePage is >= 1250 and <= 1258 && decoded.Any(c => c is >= '\u0080' and <= '\u009f');

    private static bool IsUtf8Name(string name) =>
        name.Equals("utf-8", StringComparison.OrdinalIgnoreCase) || name.Equals("utf8", StringComparison.OrdinalIgnoreCase);

    private static string? FindHeader(ReadOnlySpan<byte> content, ReadOnlySpan<byte> key)
    {
        var position = 0;
        while (position < content.Length)
        {
            var end = content[position..].IndexOf((byte)'\n');
            end = end < 0 ? content.Length : position + end;
            if (end == position)
                return null;
            var line = content[position..end];
            if (line.Length > key.Length && line.StartsWith(key) && line[key.Length] == (byte)' ')
                return Encoding.Latin1.GetString(line[(key.Length + 1)..]);
            position = end + 1;
        }
        return null;
    }

    private static bool NextLine(string text, int position, out int length, out int trimmed)
    {
        if (position >= text.Length)
        {
            length = trimmed = 0;
            return false;
        }

        var newline = text.IndexOf('\n', position);
        length = newline < 0 ? text.Length - position : newline - position + 1;
        trimmed = length;
        while (trimmed > 0 && IsGitSpace(text[position + trimmed - 1]))
            trimmed--;
        return true;
    }

    private static string ReadHex(string sha, ReadOnlySpan<byte> hex)
    {
        foreach (var digit in hex)
        {
            if (!char.IsAsciiHexDigit((char)digit))
                throw new InvalidDataException($"Commit {sha} has a malformed object id.");
        }
        return Encoding.ASCII.GetString(hex).ToLowerInvariant();
    }

    // strtoumax over the leading digits; true overflow saturates like the C library does.
    private static ulong ParseUnsigned(ReadOnlySpan<byte> digits, out bool overflow)
    {
        overflow = false;
        ulong value = 0;
        foreach (var digit in digits)
        {
            if (!char.IsAsciiDigit((char)digit))
                break;
            var next = (ulong)(digit - '0');
            if (value > (ulong.MaxValue - next) / 10)
            {
                overflow = true;
                return ulong.MaxValue;
            }
            value = value * 10 + next;
        }
        return value;
    }

    // git's isspace: space, tab, line feed and carriage return only.
    internal static bool IsGitSpace(char c) => c is ' ' or '\t' or '\n' or '\r';
}
```

- [ ] **Step 7: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.CommitObjectParserTests`
Expected: PASS, 35 tests (7 + 3 + 7 + 6 + 4 + 3 theory rows, 5 facts).

- [ ] **Step 8: Commit**

```bash
csharpier format src/Darkraise/Git/Objects/CommitObjectParser.cs tests/Darkraise.Tests/Git/CommitObjectParserTests.cs tests/Darkraise.Tests/Git/CrossCheck/SyntheticHistory.cs
git add src/Darkraise/Git/Objects/CommitObjectParser.cs tests/Darkraise.Tests/Git/CommitObjectParserTests.cs tests/Darkraise.Tests/Git/CrossCheck/SyntheticHistory.cs
git commit -m "feat(git): parse commit objects like git log"
```

---

### Task 2: Mailmap

**Files:**
- Create: `src/Darkraise/Git/Log/Mailmap.cs`
- Test: `tests/Darkraise.Tests/Git/MailmapTests.cs`

**Interfaces:**
- Consumes: `CommitObjectParser.IsGitSpace` (Task 1); `ObjectStoreSupport.ParseConfig`, `ObjectDirectories.ReadShared`, `CatFileOracle.LayoutAsync` (F1); `GitSignature`, `RepositoryLayout`, `GitTestEnvironment` (F0)
- Produces: `Mailmap` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/MailmapTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class MailmapTests : IDisposable
{
    private const string Entries =
        "# a comment\n"
        + "Proper Name <proper@example.invalid>\n"
        + "<fixed@example.invalid> <old@example.invalid>\n"
        + "Both Fixed <both@example.invalid> <Mixed@Example.Invalid>\n"
        + "Named Only <named@example.invalid> Commit Name <shared@example.invalid>\r\n"
        + "Other Named <other@example.invalid> Other Name <shared@example.invalid>\n"
        + "  Padded   <padded@example.invalid>   # trailing text\n"
        + "Nobody <> <empty-first@example.invalid>\n"
        + "Empty Old <empty-old@example.invalid> <>\n"
        + "Later Wins <proper@example.invalid>\n";

    private static readonly string[] Contacts =
    [
        "someone <proper@example.invalid>",
        "x <old@example.invalid>",
        "Y <MIXED@example.INVALID>",
        "Commit Name <shared@example.invalid>",
        "COMMIT NAME <SHARED@EXAMPLE.INVALID>",
        "Unknown Name <shared@example.invalid>",
        "other name <shared@example.invalid>",
        "p <padded@example.invalid>",
        "n <empty-first@example.invalid>",
        "e <>",
        "Untouched <untouched@example.invalid>",
        "Ünïcödé <PROPER@example.invalid>",
    ];

    private readonly GitTestEnvironment _environment = new();

    private static string Format(GitSignature signature) => $"{signature.Name} <{signature.Email}>";

    private static GitSignature Signature(string contact)
    {
        var less = contact.IndexOf('<');
        return new GitSignature(contact[..less].TrimEnd(), contact[(less + 1)..^1], DateTimeOffset.UnixEpoch);
    }

    private async Task AssertMatchesCheckMailmapAsync(string repository, Mailmap mailmap)
    {
        var expected = (await _environment.GitAsync(repository, ["check-mailmap", .. Contacts])).Split('\n').ToArray();

        Assert.Equal(expected, Contacts.Select(contact => Format(mailmap.Apply(Signature(contact)))).ToArray());
    }

    [Fact]
    public async Task The_work_tree_mailmap_maps_like_git_check_mailmap()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await File.WriteAllTextAsync(Path.Combine(repository, ".mailmap"), Entries);

        var mailmap = Mailmap.Load(await CatFileOracle.LayoutAsync(_environment, repository));

        await AssertMatchesCheckMailmapAsync(repository, mailmap);
        Assert.Equal("Later Wins", mailmap.Apply(Signature("a <proper@example.invalid>")).Name);
    }

    [Fact]
    public async Task Mailmap_file_from_the_repository_config_is_read_after_the_work_tree_file()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await File.WriteAllTextAsync(Path.Combine(repository, ".mailmap"), "Tree Name <proper@example.invalid>\n");
        await File.WriteAllTextAsync(Path.Combine(repository, "extra.mailmap"), Entries);
        await _environment.GitAsync(repository, "config", "mailmap.file", "extra.mailmap");

        var mailmap = Mailmap.Load(await CatFileOracle.LayoutAsync(_environment, repository));

        await AssertMatchesCheckMailmapAsync(repository, mailmap);
    }

    [Fact]
    public async Task No_mailmap_leaves_signatures_unchanged()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var signature = new GitSignature("Name", "name@example.invalid", DateTimeOffset.UnixEpoch);

        var mailmap = Mailmap.Load(await CatFileOracle.LayoutAsync(_environment, repository));

        Assert.Equal(0, mailmap.Count);
        Assert.Same(signature, mailmap.Apply(signature));
    }

    [Theory]
    [InlineData("nul")]
    [InlineData("long line")]
    [InlineData("invalid utf-8")]
    [InlineData("replacement character")]
    public async Task Files_git_would_read_differently_are_refused(string defect)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        byte[] content = defect switch
        {
            "nul" => [.. "Name <a@x>"u8, 0, .. " <b@x>\n"u8],
            "long line" => Encoding.ASCII.GetBytes("Name <a@x> " + new string('x', 1012) + "\n"),
            "invalid utf-8" => [.. "Na"u8, 0xFF, .. "me <a@x>\n"u8],
            _ => Encoding.UTF8.GetBytes("Na�me <a@x>\n"),
        };
        await File.WriteAllBytesAsync(Path.Combine(repository, ".mailmap"), content);
        var layout = await CatFileOracle.LayoutAsync(_environment, repository);

        Assert.Throws<InvalidDataException>(() => Mailmap.Load(layout));
    }

    [Fact]
    public async Task A_line_git_reads_whole_is_accepted()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var line = "Long Name <long@example.invalid> " + new string('x', 989);
        Assert.Equal(1022, line.Length);
        await File.WriteAllTextAsync(Path.Combine(repository, ".mailmap"), line + "\n");

        var mailmap = Mailmap.Load(await CatFileOracle.LayoutAsync(_environment, repository));

        Assert.Equal("Long Name", mailmap.Apply(Signature("n <long@example.invalid>")).Name);
    }

    [Fact]
    public void Lookups_fold_ascii_case_only()
    {
        var mailmap = Mailmap.Parse("Mapped <mapped@x> <ÄBC@x>\n");

        // strcasecmp folds x/X but not ä/Ä.
        Assert.Equal("Mapped", mailmap.Apply(Signature("n <ÄBC@X>")).Name);
        Assert.Equal("n", mailmap.Apply(Signature("n <äBC@x>")).Name);
    }

    public void Dispose() => _environment.Dispose();
}
```

`git check-mailmap` applies the same mailmap sources as `git log`, so it is the oracle for every contact, including the case-folded ones, the name-refined ones, the empty-address forms and the later line that overrides an earlier one. The refused files are the ones git would read byte by byte differently from a string comparison; `A_line_git_reads_whole_is_accepted` pins the 1022-byte boundary.

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.MailmapTests`
Expected: build fails with CS0246 (`Mailmap` could not be found).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Log/Mailmap.cs`:

```csharp
using System.Text;
using Darkraise.Git.Layout;
using Darkraise.Git.Objects;

namespace Darkraise.Git.Log;

// git's mailmap.c: entries keyed by commit email, optionally refined by commit name, both compared with
// ASCII-only case folding (strcasecmp); a later line replaces what an earlier line set for the same key.
public sealed class Mailmap
{
    private const int MaxLineLength = 1022;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly Dictionary<string, Entry> _entries = new(AsciiCaseInsensitiveComparer.Instance);

    private sealed class Entry
    {
        public string? Name { get; set; }

        public string? Email { get; set; }

        public Dictionary<string, (string? Name, string? Email)> ByName { get; } = new(AsciiCaseInsensitiveComparer.Instance);
    }

    internal int Count => _entries.Count;

    // Work-tree .mailmap, then the mailmap.file named in the repository's own config files; includes and the
    // global and system config are not read here (GitHistory asks git for the effective value).
    // InvalidDataException for a file git would read differently from this class (see AddFile and AddText).
    public static Mailmap Load(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return Load(layout, ReadMailmapFileSetting(layout));
    }

    internal static Mailmap Load(RepositoryLayout layout, string? mailmapFile)
    {
        var mailmap = new Mailmap();
        if (layout.WorkTree is not null)
            mailmap.AddFile(Path.Combine(layout.WorkTree, ".mailmap"), followLinks: false);
        if (!string.IsNullOrEmpty(mailmapFile))
            mailmap.AddFile(Path.Combine(layout.WorkTree ?? layout.GitDir, mailmapFile), followLinks: true);
        return mailmap;
    }

    internal static Mailmap Parse(string text)
    {
        var mailmap = new Mailmap();
        mailmap.AddText(text);
        return mailmap;
    }

    public GitSignature Apply(GitSignature signature)
    {
        ArgumentNullException.ThrowIfNull(signature);

        if (!_entries.TryGetValue(signature.Email, out var entry))
            return signature;

        var (name, email) = (entry.Name, entry.Email);
        if (entry.ByName.Count > 0 && entry.ByName.TryGetValue(signature.Name, out var byName))
            (name, email) = byName;
        if (name is null && email is null)
            return signature;

        return signature with
        {
            Name = name ?? signature.Name,
            Email = email ?? signature.Email,
        };
    }

    private void AddFile(string path, bool followLinks)
    {
        byte[] bytes;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || (!followLinks && info.LinkTarget is not null))
                return;
            bytes = File.ReadAllBytes(path);
        }
        catch (DirectoryNotFoundException)
        {
            return;
        }
        catch (FileNotFoundException)
        {
            return;
        }

        // git reads lines with fgets into a 1024-byte buffer and parses each as a C string. A NUL byte, a line
        // the buffer would split, or invalid UTF-8 would make git compare other bytes than this reader's
        // strings, so such a file is refused and the caller reads the history through git.
        if (bytes.AsSpan().IndexOf((byte)0) >= 0)
            throw new InvalidDataException($"Mailmap '{path}' contains a NUL byte.");
        var start = 0;
        while (start < bytes.Length)
        {
            var newline = Array.IndexOf(bytes, (byte)'\n', start);
            var end = newline < 0 ? bytes.Length : newline;
            if (end - start > MaxLineLength)
                throw new InvalidDataException($"Mailmap '{path}' has a line longer than git reads at once.");
            start = end + 1;
        }

        string text;
        try
        {
            // Bytes, not ReadAllText: git keeps a byte-order mark as part of the first line.
            text = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException($"Mailmap '{path}' is not valid UTF-8.", exception);
        }
        AddText(text);
    }

    private void AddText(string text)
    {
        // A commit identity that is not valid UTF-8 reaches this class with U+FFFD in it, so an entry holding
        // U+FFFD could match where git's byte comparison does not.
        if (text.Contains('�'))
            throw new InvalidDataException("A mailmap entry contains U+FFFD.");

        foreach (var line in text.Split('\n'))
        {
            if (line.Length == 0 || line[0] == '#')
                continue;

            var rest = ParseNameAndEmail(line, allowEmptyEmail: false, out var newName, out var newEmail);
            string? oldName = null;
            string? oldEmail = null;
            if (rest is not null)
                ParseNameAndEmail(rest, allowEmptyEmail: true, out oldName, out oldEmail);
            if (newEmail is not null)
                AddMapping(newName, newEmail, oldName, oldEmail);
        }
    }

    private void AddMapping(string? newName, string? newEmail, string? oldName, string? oldEmail)
    {
        if (oldEmail is null)
        {
            oldEmail = newEmail!;
            newEmail = null;
        }

        if (!_entries.TryGetValue(oldEmail, out var entry))
        {
            entry = new Entry();
            _entries[oldEmail] = entry;
        }

        if (oldName is null)
        {
            if (newName is not null)
                entry.Name = newName;
            if (newEmail is not null)
                entry.Email = newEmail;
        }
        else
        {
            entry.ByName[oldName] = (newName, newEmail);
        }
    }

    // Returns the text after the closing '>', or null at the end of the line or when no address was found.
    private static string? ParseNameAndEmail(string buffer, bool allowEmptyEmail, out string? name, out string? email)
    {
        name = email = null;
        var left = buffer.IndexOf('<');
        if (left < 0)
            return null;
        var right = buffer.IndexOf('>', left + 1);
        if (right < 0 || (!allowEmptyEmail && left + 1 == right))
            return null;

        var start = 0;
        while (start < left && CommitObjectParser.IsGitSpace(buffer[start]))
            start++;
        var end = left - 1;
        while (end > start && CommitObjectParser.IsGitSpace(buffer[end]))
            end--;
        name = start <= end ? buffer[start..(end + 1)] : null;
        email = buffer[(left + 1)..right];
        return right + 1 < buffer.Length ? buffer[(right + 1)..] : null;
    }

    private static string? ReadMailmapFileSetting(RepositoryLayout layout)
    {
        string? value = null;
        foreach (var path in new[] { Path.Combine(layout.CommonDir, "config"), Path.Combine(layout.GitDir, "config.worktree") })
        {
            var text = ObjectDirectories.ReadShared(path);
            if (text is null)
                continue;
            foreach (var entry in ObjectStoreSupport.ParseConfig(text))
            {
                if (entry.Section == "mailmap" && entry.Subsection is null && entry.Key == "file")
                    value = entry.Value;
            }
        }

        if (value is not null && value.StartsWith("~/", StringComparison.Ordinal))
        {
            var home =
                Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            value = Path.Combine(home, value[2..]);
        }
        return value;
    }

    private sealed class AsciiCaseInsensitiveComparer : IEqualityComparer<string>
    {
        public static readonly AsciiCaseInsensitiveComparer Instance = new();

        public bool Equals(string? x, string? y)
        {
            if (x is null || y is null)
                return x is null && y is null;
            if (x.Length != y.Length)
                return false;
            for (var i = 0; i < x.Length; i++)
            {
                if (Fold(x[i]) != Fold(y[i]))
                    return false;
            }
            return true;
        }

        public int GetHashCode(string value)
        {
            var hash = new HashCode();
            foreach (var c in value)
                hash.Add(Fold(c));
            return hash.ToHashCode();
        }

        private static char Fold(char c) => c is >= 'A' and <= 'Z' ? (char)(c + 32) : c;
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.MailmapTests`
Expected: PASS, 9 tests (4 theory rows, 5 facts).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Log/Mailmap.cs tests/Darkraise.Tests/Git/MailmapTests.cs
git add src/Darkraise/Git/Log/Mailmap.cs tests/Darkraise.Tests/Git/MailmapTests.cs
git commit -m "feat(git): apply mailmap like git"
```

---

### Task 3: Commit-graph reader

**Files:**
- Create: `src/Darkraise/Git/Objects/SharedFile.cs`
- Create: `src/Darkraise/Git/Objects/ChunkTable.cs`
- Create: `src/Darkraise/Git/Objects/CommitGraph.cs`
- Test: `tests/Darkraise.Tests/Git/CommitGraphTests.cs`

**Interfaces:**
- Consumes: `ObjectId`, `ObjectDatabase.Directories`, `CatFileOracle.LayoutAsync` (F1); `SyntheticHistory` (Task 1); `GitTestEnvironment` (F0)
- Produces: `SharedFile`, `ChunkTable`, `CommitGraph` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/CommitGraphTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Objects;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

public sealed class CommitGraphTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<CommitGraph?> LoadAsync(string repository) =>
        CommitGraph.Load(ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository)).Directories);

    private static string GraphDirectory(string repository) => Path.Combine(repository, ".git", "objects", "info");

    // Every commit git reaches, with the parents, committer date and tree git reports for it.
    private async Task AssertMatchesGitAsync(string repository, CommitGraph graph)
    {
        var lines = (await _environment.GitAsync(repository, "log", "--all", "--format=%H %ct %T %P")).Split('\n');
        Assert.Equal(lines.Length, graph.Count);
        var parents = new List<int>();
        foreach (var line in lines)
        {
            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.True(graph.TryFind(Convert.FromHexString(fields[0]), out var position), fields[0]);
            Assert.Equal(fields[0], graph.Sha(position));
            Assert.Equal(ulong.Parse(fields[1]), graph.CommitDate(position));
            Assert.Equal(fields[2], graph.Tree(position));
            graph.GetParents(position, parents);
            Assert.Equal(fields.Skip(3), parents.Select(graph.Sha));
        }
    }

    // Corrected commit dates by definition: at least the commit's own date, and above every parent's.
    private static void AssertCorrectedCommitDates(CommitGraph graph)
    {
        var parents = new List<int>();
        for (var position = 0; position < graph.Count; position++)
        {
            graph.GetParents(position, parents);
            var expected = parents.Select(parent => graph.Generation(parent) + 1).Append(graph.CommitDate(position)).Max();
            Assert.Equal(expected, graph.Generation(position));
        }
    }

    [Fact]
    public async Task No_graph_loads_as_null()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "one");

        Assert.Null(await LoadAsync(repository));
    }

    [Fact]
    public async Task A_single_graph_file_matches_git_including_octopus_edges()
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "dag", seed: 3, commits: 300);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");

        var graph = await LoadAsync(repository);

        Assert.NotNull(graph);
        Assert.Equal(1, graph.LayerCount);
        Assert.True(graph.HasCorrectedCommitDates);
        await AssertMatchesGitAsync(repository, graph);
        AssertCorrectedCommitDates(graph);
        Assert.False(graph.TryFind(new byte[20], out _));
    }

    [Fact]
    public async Task Generation_version_one_stores_topological_levels()
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "dag", seed: 4, commits: 120);
        await _environment.GitAsync(repository, "-c", "commitGraph.generationVersion=1", "commit-graph", "write", "--reachable");

        var graph = (await LoadAsync(repository))!;

        Assert.False(graph.HasCorrectedCommitDates);
        var parents = new List<int>();
        for (var position = 0; position < graph.Count; position++)
        {
            graph.GetParents(position, parents);
            Assert.Equal(
                parents.Select(parent => graph.Generation(parent) + 1).DefaultIfEmpty(1UL).Max(),
                graph.Generation(position)
            );
        }
    }

    [Fact]
    public async Task Corrected_dates_past_the_offset_range_use_the_overflow_chunk()
    {
        // A child dated 3 billion seconds before its parent needs an offset beyond 31 bits.
        var repository = await _environment.InitRepositoryAsync("skew");
        var script =
            "commit refs/heads/main\nmark :1\ncommitter A <a@x> 3000000000 +0000\ndata 1\na\n\n"
            + "commit refs/heads/main\nmark :2\ncommitter A <a@x> 100 +0000\ndata 1\nb\nfrom :1\n\n";
        await SyntheticHistory.ImportAsync(_environment, repository, Encoding.ASCII.GetBytes(script));
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var graphBytes = await File.ReadAllBytesAsync(Path.Combine(GraphDirectory(repository), "commit-graph"));
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");

        var graph = (await LoadAsync(repository))!;

        Assert.True(graphBytes.AsSpan().IndexOf("GDO2"u8) > 0);
        Assert.True(graph.TryFind(Convert.FromHexString(head), out var position));
        Assert.Equal(100UL, graph.CommitDate(position));
        Assert.Equal(3_000_000_001UL, graph.Generation(position));
    }

    [Fact]
    public async Task A_split_chain_matches_git_across_layers()
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "split", seed: 5, commits: 150);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        for (var layer = 0; layer < 2; layer++)
        {
            await _environment.GitAsync(repository, "checkout", "-q", "-b", $"one{layer}", "main");
            await _environment.CommitFileAsync(repository, $"o{layer}.txt", "o", $"one {layer}");
            await _environment.GitAsync(repository, "checkout", "-q", "-b", $"two{layer}", "main");
            await _environment.CommitFileAsync(repository, $"t{layer}.txt", "t", $"two {layer}");
            await _environment.GitAsync(repository, "checkout", "-q", "main");
            await _environment.CommitFileAsync(repository, $"m{layer}.txt", "m", $"main {layer}");
            await _environment.GitAsync(repository, "merge", "-q", "-m", $"octopus {layer}", $"one{layer}", $"two{layer}");
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");
        }

        var graph = (await LoadAsync(repository))!;

        Assert.Equal(3, graph.LayerCount);
        Assert.True(graph.HasCorrectedCommitDates);
        await AssertMatchesGitAsync(repository, graph);
        AssertCorrectedCommitDates(graph);
    }

    [Fact]
    public async Task A_chain_stops_at_its_first_unusable_layer()
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "broken", seed: 6, commits: 60);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        for (var layer = 0; layer < 2; layer++)
        {
            await _environment.CommitFileAsync(repository, $"l{layer}.txt", "l", $"layer {layer}");
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");
        }
        var chainDirectory = Path.Combine(GraphDirectory(repository), "commit-graphs");
        var layers = File.ReadAllLines(Path.Combine(chainDirectory, "commit-graph-chain"));
        Assert.Equal(3, layers.Length);
        var top = Path.Combine(chainDirectory, $"graph-{layers[2]}.graph");
        File.SetAttributes(top, FileAttributes.Normal);

        File.WriteAllBytes(top, [.. "XXXX"u8, .. File.ReadAllBytes(top).AsSpan(4)]);
        Assert.Equal(2, (await LoadAsync(repository))!.LayerCount);
        var middle = Path.Combine(chainDirectory, $"graph-{layers[1]}.graph");
        File.SetAttributes(middle, FileAttributes.Normal);
        File.Delete(middle);
        Assert.Equal(1, (await LoadAsync(repository))!.LayerCount);
    }

    [Fact]
    public async Task A_graph_in_an_alternate_is_found_and_an_unreadable_one_is_ignored()
    {
        var source = await _environment.InitRepositoryAsync("source");
        await _environment.CommitFileAsync(source, "a.txt", "a", "one");
        await _environment.GitAsync(source, "commit-graph", "write", "--reachable");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--shared", source, clone);

        Assert.Equal(1, (await LoadAsync(clone))!.Count);
        var file = Path.Combine(GraphDirectory(source), "commit-graph");
        File.SetAttributes(file, FileAttributes.Normal);
        File.WriteAllBytes(file, File.ReadAllBytes(file).AsSpan(0, 100).ToArray());
        Assert.Null(await LoadAsync(clone));
    }

    public void Dispose() => _environment.Dispose();
}
```

The oracle is `git log --all --format=%H %ct %T %P` for every commit the graph holds. Corrected commit dates are checked against their definition (at least the commit's own date and one more than every parent's), topological levels against theirs, and the overflow chunk with a child dated three billion seconds before its parent.

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.CommitGraphTests`
Expected: build fails with CS0246 (`CommitGraph` could not be found).

- [ ] **Step 3: Write the file reader and the chunk table**

Commit-graph, multi-pack-index and shallow files are read as raw bytes (a `StreamReader` would strip a byte-order mark git does not strip). Create `src/Darkraise/Git/Objects/SharedFile.cs`:

```csharp
namespace Darkraise.Git.Objects;

internal static class SharedFile
{
    // The whole file as bytes (no byte-order-mark detection, unlike a StreamReader), opened so git can still
    // replace or delete it; null when it does not exist.
    public static byte[]? ReadAll(string path)
    {
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 1
            );
            if (stream.Length > Array.MaxLength)
                throw new InvalidDataException($"'{path}' is too large to read.");
            var data = new byte[stream.Length];
            stream.ReadExactly(data);
            return data;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }
}
```

Create `src/Darkraise/Git/Objects/ChunkTable.cs`:

```csharp
using System.Buffers.Binary;

namespace Darkraise.Git.Objects;

// The table of contents shared by commit-graph and multi-pack-index files (git's chunk-format.c): entries of
// a 4-byte id and an 8-byte offset, closed by a zero id whose offset ends the last chunk.
internal static class ChunkTable
{
    private const int EntryLength = 12;

    // Returns null when the table is malformed: an early zero id, a misaligned or decreasing offset, a chunk
    // running into the trailing checksum, a duplicate id, or a non-zero closing id.
    public static Dictionary<uint, (int Offset, int Length)>? Read(byte[] data, int tableOffset, int count, int alignment)
    {
        if (tableOffset + (count + 1) * EntryLength > data.Length)
            return null;

        var chunks = new Dictionary<uint, (int Offset, int Length)>(count);
        var limit = (ulong)(data.Length - ObjectId.Length);
        for (var i = 0; i < count; i++)
        {
            var entry = data.AsSpan(tableOffset + i * EntryLength);
            var id = BinaryPrimitives.ReadUInt32BigEndian(entry);
            var offset = BinaryPrimitives.ReadUInt64BigEndian(entry[4..]);
            var next = BinaryPrimitives.ReadUInt64BigEndian(entry[(EntryLength + 4)..]);
            if (id == 0 || offset % (ulong)alignment != 0 || next < offset || next > limit)
                return null;
            if (!chunks.TryAdd(id, ((int)offset, (int)(next - offset))))
                return null;
        }

        var closing = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(tableOffset + count * EntryLength));
        return closing == 0 ? chunks : null;
    }

    public static uint Id(ReadOnlySpan<byte> name) => BinaryPrimitives.ReadUInt32BigEndian(name);
}
```

- [ ] **Step 4: Write the reader**

Create `src/Darkraise/Git/Objects/CommitGraph.cs`:

```csharp
using System.Buffers.Binary;

namespace Darkraise.Git.Objects;

// A commit-graph file or split chain (git's commit-graph.c, format version 1, SHA-1). Every layer is read
// whole into memory, so no file handle outlives Load. Positions are global: a layer's commits follow the
// commits of every layer below it.
internal sealed class CommitGraph
{
    private const int HeaderLength = 8;
    private const int FanoutLength = 256 * 4;
    private const int DataWidth = ObjectId.Length + 16;
    private const uint ParentNone = 0x7000_0000;
    private const uint ExtraEdgesNeeded = 0x8000_0000;
    private const uint EdgeMask = 0x7FFF_FFFF;
    private const uint LastEdge = 0x8000_0000;
    private const uint CorrectedOffsetOverflow = 0x8000_0000;

    private static readonly uint FanoutChunk = ChunkTable.Id("OIDF"u8);
    private static readonly uint LookupChunk = ChunkTable.Id("OIDL"u8);
    private static readonly uint DataChunk = ChunkTable.Id("CDAT"u8);
    private static readonly uint GenerationDataChunk = ChunkTable.Id("GDA2"u8);
    private static readonly uint GenerationOverflowChunk = ChunkTable.Id("GDO2"u8);
    private static readonly uint ExtraEdgesChunk = ChunkTable.Id("EDGE"u8);
    private static readonly uint BaseGraphsChunk = ChunkTable.Id("BASE"u8);

    private readonly Layer[] _layers;

    private CommitGraph(Layer[] layers)
    {
        _layers = layers;
        Count = layers[^1].Base + layers[^1].Count;
        // git reads corrected commit dates only when every layer of the chain stores them.
        HasCorrectedCommitDates = layers.All(layer => layer.GenerationData.Length > 0);
    }

    public int Count { get; }

    public int LayerCount => _layers.Length;

    public bool HasCorrectedCommitDates { get; }

    // git's prepare_commit_graph: the first objects directory holding a usable graph wins, and a single
    // commit-graph file wins over a chain in the same directory. Returns null when there is none.
    public static CommitGraph? Load(IReadOnlyList<string> objectDirectories)
    {
        ArgumentNullException.ThrowIfNull(objectDirectories);

        foreach (var directory in objectDirectories)
        {
            var single = Layer.TryRead(Path.Combine(directory, "info", "commit-graph"));
            if (single is not null)
                return new CommitGraph([single]);

            var chain = LoadChain(directory, objectDirectories);
            if (chain is not null)
                return chain;
        }
        return null;
    }

    public bool TryFind(ReadOnlySpan<byte> id, out int position)
    {
        for (var i = _layers.Length - 1; i >= 0; i--)
        {
            if (_layers[i].TryFind(id, out var index))
            {
                position = _layers[i].Base + index;
                return true;
            }
        }
        position = -1;
        return false;
    }

    public string Sha(int position)
    {
        var (layer, index) = Locate(position);
        return ObjectId.ToHex(layer.Id(index));
    }

    public string Tree(int position)
    {
        var (layer, index) = Locate(position);
        return ObjectId.ToHex(layer.Entry(index)[..ObjectId.Length]);
    }

    public ulong CommitDate(int position)
    {
        var (layer, index) = Locate(position);
        var entry = layer.Entry(index);
        var high = BinaryPrimitives.ReadUInt32BigEndian(entry[(ObjectId.Length + 8)..]) & 0x3;
        var low = BinaryPrimitives.ReadUInt32BigEndian(entry[(ObjectId.Length + 12)..]);
        return ((ulong)high << 32) | low;
    }

    // The corrected commit date when every layer stores one, otherwise the topological level.
    public ulong Generation(int position)
    {
        var (layer, index) = Locate(position);
        if (!HasCorrectedCommitDates)
            return BinaryPrimitives.ReadUInt32BigEndian(layer.Entry(index)[(ObjectId.Length + 8)..]) >> 2;

        var offset = BinaryPrimitives.ReadUInt32BigEndian(layer.GenerationData.Span[(index * 4)..]);
        if ((offset & CorrectedOffsetOverflow) == 0)
            return CommitDate(position) + offset;

        var slot = (int)(offset ^ CorrectedOffsetOverflow);
        if (slot >= layer.GenerationOverflow.Length / 8)
            throw new InvalidDataException($"Commit-graph '{layer.Path}' has a generation overflow slot out of range.");
        return CommitDate(position) + BinaryPrimitives.ReadUInt64BigEndian(layer.GenerationOverflow.Span[(slot * 8)..]);
    }

    public void GetParents(int position, List<int> parents)
    {
        ArgumentNullException.ThrowIfNull(parents);
        parents.Clear();

        var (layer, index) = Locate(position);
        var entry = layer.Entry(index);
        var first = BinaryPrimitives.ReadUInt32BigEndian(entry[ObjectId.Length..]);
        if (first == ParentNone)
            return;
        parents.Add(CheckPosition(layer, first));

        var second = BinaryPrimitives.ReadUInt32BigEndian(entry[(ObjectId.Length + 4)..]);
        if (second == ParentNone)
            return;
        if ((second & ExtraEdgesNeeded) == 0)
        {
            parents.Add(CheckPosition(layer, second));
            return;
        }

        var edges = layer.ExtraEdges.Span;
        var slot = (int)(second & EdgeMask);
        uint edge;
        do
        {
            if (slot >= edges.Length / 4)
                throw new InvalidDataException($"Commit-graph '{layer.Path}' has an extra-edge pointer out of range.");
            edge = BinaryPrimitives.ReadUInt32BigEndian(edges[(slot * 4)..]);
            parents.Add(CheckPosition(layer, edge & EdgeMask));
            slot++;
        } while ((edge & LastEdge) == 0);
    }

    private int CheckPosition(Layer layer, uint position)
    {
        // A layer may only point at itself or the layers below it.
        if (position >= (uint)(layer.Base + layer.Count))
            throw new InvalidDataException($"Commit-graph '{layer.Path}' has a parent position out of range.");
        return (int)position;
    }

    private (Layer Layer, int Index) Locate(int position)
    {
        if ((uint)position >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(position));
        for (var i = _layers.Length - 1; ; i--)
        {
            if (position >= _layers[i].Base)
                return (_layers[i], position - _layers[i].Base);
        }
    }

    // git's load_commit_graph_chain_fd_st: layers load bottom up; a layer that is missing, unreadable or does
    // not name the layers below it in its BASE chunk ends the chain, and the valid prefix is still used.
    private static CommitGraph? LoadChain(string directory, IReadOnlyList<string> objectDirectories)
    {
        var chainPath = Path.Combine(directory, "info", "commit-graphs", "commit-graph-chain");
        var bytes = SharedFile.ReadAll(chainPath);
        if (bytes is null || bytes.Length < ObjectId.HexLength)
            return null;
        var text = System.Text.Encoding.Latin1.GetString(bytes);

        var hashes = new List<byte[]>();
        var layers = new List<Layer>();
        var count = text.Length / (ObjectId.HexLength + 1);
        var lines = text.Split('\n');
        for (var i = 0; i < count && i < lines.Length; i++)
        {
            // Like git's get_oid_hex, only the first 40 characters of a line are read.
            if (lines[i].Length < ObjectId.HexLength || !lines[i][..ObjectId.HexLength].All(char.IsAsciiHexDigit))
                break;
            var line = lines[i][..ObjectId.HexLength];
            hashes.Add(Convert.FromHexString(line));

            Layer? layer = null;
            foreach (var source in objectDirectories)
            {
                layer = Layer.TryRead(Path.Combine(source, "info", "commit-graphs", $"graph-{line.ToLowerInvariant()}.graph"));
                if (layer is not null)
                    break;
            }
            if (layer is null || !layer.HasBases(hashes, layers))
                break;

            layer.Base = layers.Count == 0 ? 0 : layers[^1].Base + layers[^1].Count;
            layers.Add(layer);
        }

        return layers.Count == 0 ? null : new CommitGraph([.. layers]);
    }

    private sealed class Layer
    {
        private readonly byte[] _data;
        private readonly int _fanoutOffset;
        private readonly int _lookupOffset;
        private readonly int _dataOffset;
        private readonly ReadOnlyMemory<byte> _baseGraphs;

        private Layer(
            string path,
            byte[] data,
            int count,
            int fanoutOffset,
            int lookupOffset,
            int dataOffset,
            ReadOnlyMemory<byte> generationData,
            ReadOnlyMemory<byte> generationOverflow,
            ReadOnlyMemory<byte> extraEdges,
            ReadOnlyMemory<byte> baseGraphs
        )
        {
            Path = path;
            _data = data;
            Count = count;
            _fanoutOffset = fanoutOffset;
            _lookupOffset = lookupOffset;
            _dataOffset = dataOffset;
            GenerationData = generationData;
            GenerationOverflow = generationOverflow;
            ExtraEdges = extraEdges;
            _baseGraphs = baseGraphs;
        }

        public string Path { get; }

        public int Count { get; }

        public int Base { get; set; }

        public ReadOnlyMemory<byte> GenerationData { get; }

        public ReadOnlyMemory<byte> GenerationOverflow { get; }

        public ReadOnlyMemory<byte> ExtraEdges { get; }

        public ReadOnlySpan<byte> Checksum => _data.AsSpan(_data.Length - ObjectId.Length);

        // Null when the file is absent or is not a usable version-1 SHA-1 commit-graph, as git ignores it then.
        public static Layer? TryRead(string path)
        {
            var data = SharedFile.ReadAll(path);
            return data is null ? null : Parse(path, data);
        }

        private static Layer? Parse(string path, byte[] data)
        {
            if (data.Length < HeaderLength + 4 * 12 + FanoutLength + ObjectId.Length)
                return null;
            if (!data.AsSpan(0, 4).SequenceEqual("CGPH"u8) || data[4] != 1 || data[5] != 1)
                return null;
            int chunkCount = data[6];
            if (data.Length < HeaderLength + (chunkCount + 1) * 12 + FanoutLength + ObjectId.Length)
                return null;

            var chunks = ChunkTable.Read(data, HeaderLength, chunkCount, alignment: 1);
            if (
                chunks is null
                || !chunks.TryGetValue(FanoutChunk, out var fanout)
                || !chunks.TryGetValue(LookupChunk, out var lookup)
                || !chunks.TryGetValue(DataChunk, out var commitData)
                || fanout.Length != FanoutLength
            )
                return null;

            uint previous = 0;
            for (var i = 0; i < 256; i++)
            {
                var value = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(fanout.Offset + i * 4));
                if (value < previous)
                    return null;
                previous = value;
            }
            if (previous > int.MaxValue)
                return null;
            var count = (int)previous;
            if (lookup.Length / ObjectId.Length != count || commitData.Length / DataWidth != count)
                return null;

            var generation =
                chunks.TryGetValue(GenerationDataChunk, out var g) && g.Length / 4 == count
                    ? data.AsMemory(g.Offset, g.Length)
                    : ReadOnlyMemory<byte>.Empty;
            return new Layer(
                path,
                data,
                count,
                fanout.Offset,
                lookup.Offset,
                commitData.Offset,
                generation,
                Slice(data, chunks, GenerationOverflowChunk),
                Slice(data, chunks, ExtraEdgesChunk),
                Slice(data, chunks, BaseGraphsChunk)
            );
        }

        private static ReadOnlyMemory<byte> Slice(byte[] data, Dictionary<uint, (int Offset, int Length)> chunks, uint id) =>
            chunks.TryGetValue(id, out var chunk) ? data.AsMemory(chunk.Offset, chunk.Length) : ReadOnlyMemory<byte>.Empty;

        // git's add_graph_to_chain: layer n lists the n layers below it, in chain order, in its BASE chunk.
        public bool HasBases(List<byte[]> chainHashes, List<Layer> below)
        {
            var n = below.Count;
            if (n == 0)
                return true;
            if (_baseGraphs.Length / ObjectId.Length < n)
                return false;
            for (var i = 0; i < n; i++)
            {
                var listed = _baseGraphs.Span.Slice(i * ObjectId.Length, ObjectId.Length);
                if (!listed.SequenceEqual(chainHashes[i]) || !below[i].Checksum.SequenceEqual(chainHashes[i]))
                    return false;
            }
            return true;
        }

        public ReadOnlySpan<byte> Id(int index) => _data.AsSpan(_lookupOffset + index * ObjectId.Length, ObjectId.Length);

        public ReadOnlySpan<byte> Entry(int index) => _data.AsSpan(_dataOffset + index * DataWidth, DataWidth);

        public bool TryFind(ReadOnlySpan<byte> id, out int index)
        {
            var first = id[0];
            var low = first == 0 ? 0 : (int)BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_fanoutOffset + (first - 1) * 4));
            var high = (int)BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_fanoutOffset + first * 4)) - 1;
            while (low <= high)
            {
                var middle = low + (high - low) / 2;
                var comparison = Id(middle).SequenceCompareTo(id);
                if (comparison == 0)
                {
                    index = middle;
                    return true;
                }
                if (comparison < 0)
                    low = middle + 1;
                else
                    high = middle - 1;
            }
            index = -1;
            return false;
        }
    }
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.CommitGraphTests`
Expected: PASS, 7 tests.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Objects/SharedFile.cs src/Darkraise/Git/Objects/ChunkTable.cs src/Darkraise/Git/Objects/CommitGraph.cs tests/Darkraise.Tests/Git/CommitGraphTests.cs
git add src/Darkraise/Git/Objects/SharedFile.cs src/Darkraise/Git/Objects/ChunkTable.cs src/Darkraise/Git/Objects/CommitGraph.cs tests/Darkraise.Tests/Git/CommitGraphTests.cs
git commit -m "feat(git): read commit-graph files and chains"
```

---

### Task 4: Multi-pack-index lookup in the read session

**Files:**
- Create: `src/Darkraise/Git/Objects/MultiPackIndex.cs`
- Modify: `src/Darkraise/Git/Objects/ObjectReadSession.cs` (F1 Task 10's version: the fields, `TryRead`, `Dispose`, `TryLocate`, `LoadNewPacks`, and three new methods)
- Test: `tests/Darkraise.Tests/Git/MultiPackIndexTests.cs`

**Interfaces:**
- Consumes: `SharedFile`, `ChunkTable` (Task 3); `ObjectReadSession`, `PackFile`, `PackIndex`, `ObjectId`, `CatFileOracle`, `ObjectFixtures` (F1)
- Produces: `MultiPackIndex` and the session's multi-pack-index behaviour (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

Risk 2: every managed read in the engine goes through `ObjectReadSession`. F1's tests (`PackedObjectReadTests`, `ObjectReadSessionTests`, `ObjectReadSessionGcTests`) must keep passing unchanged.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/MultiPackIndexTests.cs`:

```csharp
using System.Buffers.Binary;
using System.Text;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class MultiPackIndexTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // Three packs: the fixture's history, then two more commits each repacked on their own.
    private async Task<string> CreateThreePackRepositoryAsync()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 12);
        await _environment.CommitFileAsync(repository, "second.txt", "2", "second pack");
        await _environment.GitAsync(repository, "repack", "-dq");
        await _environment.CommitFileAsync(repository, "third.txt", "3", "third pack");
        await _environment.GitAsync(repository, "repack", "-dq");
        Assert.Equal(3, ObjectFixtures.IndexPaths(repository).Count);
        return repository;
    }

    private async Task<ObjectDatabase> OpenAsync(string repository) =>
        ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));

    // A minimal version-1 file: one pack, one object at a 64-bit offset.
    private static byte[] BuildIndex(string packName, byte[] id, ulong offset)
    {
        var names = Encoding.ASCII.GetBytes(packName + "\0");
        var namesLength = (names.Length + 3) / 4 * 4;
        (string Id, int Length)[] chunks = [("PNAM", namesLength), ("OIDF", 1024), ("OIDL", 20), ("OOFF", 8), ("LOFF", 8)];
        var start = 12 + (chunks.Length + 1) * 12;
        var data = new byte[start + chunks.Sum(chunk => chunk.Length) + 20];
        "MIDX"u8.CopyTo(data);
        data[4] = 1;
        data[5] = 1;
        data[6] = (byte)chunks.Length;
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), 1);
        var position = start;
        for (var i = 0; i <= chunks.Length; i++)
        {
            var entry = data.AsSpan(12 + i * 12);
            if (i < chunks.Length)
                Encoding.ASCII.GetBytes(chunks[i].Id).CopyTo(entry);
            BinaryPrimitives.WriteUInt64BigEndian(entry[4..], (ulong)position);
            if (i < chunks.Length)
                position += chunks[i].Length;
        }

        names.CopyTo(data.AsSpan(start));
        var fanout = start + namesLength;
        for (int b = id[0]; b < 256; b++)
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(fanout + b * 4), 1);
        id.CopyTo(data.AsSpan(fanout + 1024));
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(fanout + 1044), 0);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(fanout + 1048), 0x8000_0000);
        BinaryPrimitives.WriteUInt64BigEndian(data.AsSpan(fanout + 1052), offset);
        return data;
    }

    [Fact]
    public async Task Every_packed_object_resolves_to_its_own_pack_index_offset()
    {
        var repository = await CreateThreePackRepositoryAsync();
        await _environment.CommitFileAsync(repository, "loose.txt", "loose", "loose");
        await _environment.GitAsync(repository, "multi-pack-index", "write");
        var packDirectory = ObjectFixtures.PackDirectory(repository);

        var index = MultiPackIndex.TryRead(packDirectory);

        Assert.NotNull(index);
        Assert.Equal(
            ObjectFixtures.IndexPaths(repository).Select(Path.GetFileName),
            index.IndexNames.Order(StringComparer.Ordinal)
        );
        var packIndexes = ObjectFixtures.IndexPaths(repository).ToDictionary(path => Path.GetFileName(path), PackIndex.Read);
        var found = 0;
        foreach (var sha in await CatFileOracle.ListAllAsync(_environment, repository))
        {
            var id = Convert.FromHexString(sha);
            if (!index.TryFind(id, out var pack, out var offset))
                continue;
            Assert.True(packIndexes[index.IndexName(pack)].TryFindOffset(id, out var expected));
            Assert.Equal(expected, offset);
            found++;
        }
        Assert.Equal(packIndexes.Values.Sum(packIndex => packIndex.Count), found);
        Assert.Equal(found, index.Count);
    }

    [Fact]
    public void Large_offsets_and_pack_names_are_read()
    {
        var id = Convert.FromHexString("ab" + new string('1', 38));

        var index = MultiPackIndex.Parse(BuildIndex("pack-test.pack", id, 0x1_0000_0010))!;

        Assert.True(index.TryFind(id, out var pack, out var offset));
        Assert.Equal((0, 0x1_0000_0010L), (pack, offset));
        Assert.Equal("pack-test.idx", index.IndexName(pack));
        Assert.False(index.TryFind(Convert.FromHexString("ab" + new string('2', 38)), out _, out _));
    }

    [Fact]
    public void Unusable_files_are_ignored()
    {
        var good = BuildIndex("pack-test.idx", Convert.FromHexString("ab" + new string('1', 38)), 12);
        var wrongVersion = good.ToArray();
        wrongVersion[4] = 2;
        var withBase = good.ToArray();
        withBase[7] = 1;

        Assert.NotNull(MultiPackIndex.Parse(good));
        Assert.Null(MultiPackIndex.Parse(wrongVersion));
        Assert.Null(MultiPackIndex.Parse(withBase));
        Assert.Null(MultiPackIndex.Parse([.. "XIDM"u8, .. good.AsSpan(4)]));
        Assert.Null(MultiPackIndex.Parse(good.AsSpan(0, 40).ToArray()));
    }

    [Fact]
    public async Task A_session_opens_only_the_pack_a_lookup_lands_in()
    {
        var repository = await CreateThreePackRepositoryAsync();
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        var database = await OpenAsync(repository);
        using (var before = database.OpenSession())
        {
            Assert.True(before.TryRead(head, out _));
            Assert.Equal(3, before.Packs.Count);
        }

        await _environment.GitAsync(repository, "multi-pack-index", "write");
        using var session = database.OpenSession();

        Assert.True(session.TryRead(head, out _));
        Assert.Single(session.Packs);
        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );
        Assert.Equal(3, session.Packs.Count);
    }

    [Fact]
    public async Task A_pack_written_after_the_index_is_still_searched()
    {
        var repository = await CreateThreePackRepositoryAsync();
        await _environment.GitAsync(repository, "multi-pack-index", "write");
        await _environment.CommitFileAsync(repository, "fourth.txt", "4", "fourth pack");
        await _environment.GitAsync(repository, "repack", "-dq");
        using var session = (await OpenAsync(repository)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );
    }

    [Fact]
    public async Task An_index_naming_deleted_packs_falls_back_to_the_pack_directory()
    {
        var repository = await CreateThreePackRepositoryAsync();
        await _environment.GitAsync(repository, "multi-pack-index", "write");
        var indexPath = Path.Combine(ObjectFixtures.PackDirectory(repository), "multi-pack-index");
        var stale = await File.ReadAllBytesAsync(indexPath);
        await _environment.GitAsync(repository, "repack", "-adq");
        if (File.Exists(indexPath))
            File.SetAttributes(indexPath, FileAttributes.Normal);
        await File.WriteAllBytesAsync(indexPath, stale);
        Assert.Single(ObjectFixtures.IndexPaths(repository));
        using var session = (await OpenAsync(repository)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );
    }

    [Fact]
    public async Task A_corrupt_index_is_ignored_by_the_session()
    {
        var repository = await CreateThreePackRepositoryAsync();
        await _environment.GitAsync(repository, "multi-pack-index", "write");
        var indexPath = Path.Combine(ObjectFixtures.PackDirectory(repository), "multi-pack-index");
        File.SetAttributes(indexPath, FileAttributes.Normal);
        await File.WriteAllBytesAsync(indexPath, (await File.ReadAllBytesAsync(indexPath)).AsSpan(0, 64).ToArray());
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.Null(MultiPackIndex.TryRead(ObjectFixtures.PackDirectory(repository)));
        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.MultiPackIndexTests`
Expected: build fails with CS0103 (`MultiPackIndex` does not exist in the current context).

- [ ] **Step 3: Write the reader**

Create `src/Darkraise/Git/Objects/MultiPackIndex.cs`:

```csharp
using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Git.Objects;

// A single objects/pack/multi-pack-index (git's midx.c, version 1, SHA-1). Read whole into memory, so no
// handle outlives TryRead. Incremental chains never reach this class: ObjectStoreSupport reports them first.
internal sealed class MultiPackIndex
{
    private const int HeaderLength = 12;
    private const int FanoutLength = 256 * 4;
    private const uint LargeOffsetNeeded = 0x8000_0000;

    private static readonly uint PackNames = ChunkTable.Id("PNAM"u8);
    private static readonly uint Fanout = ChunkTable.Id("OIDF"u8);
    private static readonly uint Lookup = ChunkTable.Id("OIDL"u8);
    private static readonly uint Offsets = ChunkTable.Id("OOFF"u8);
    private static readonly uint LargeOffsets = ChunkTable.Id("LOFF"u8);

    private readonly byte[] _data;
    private readonly int _fanoutOffset;
    private readonly int _lookupOffset;
    private readonly int _offsetsOffset;
    private readonly ReadOnlyMemory<byte> _largeOffsets;

    private MultiPackIndex(
        byte[] data,
        IReadOnlyList<string> indexNames,
        int count,
        int fanoutOffset,
        int lookupOffset,
        int offsetsOffset,
        ReadOnlyMemory<byte> largeOffsets
    )
    {
        _data = data;
        IndexNames = indexNames;
        Count = count;
        _fanoutOffset = fanoutOffset;
        _lookupOffset = lookupOffset;
        _offsetsOffset = offsetsOffset;
        _largeOffsets = largeOffsets;
    }

    // File names of the covered packs' .idx files, in the index's (sorted) order.
    public IReadOnlyList<string> IndexNames { get; }

    public int Count { get; }

    // Null when the directory has no multi-pack-index or it is not a usable version-1 SHA-1 file; the
    // per-pack indexes then serve every lookup.
    public static MultiPackIndex? TryRead(string packDirectory)
    {
        ArgumentNullException.ThrowIfNull(packDirectory);

        var data = SharedFile.ReadAll(Path.Combine(packDirectory, "multi-pack-index"));
        return data is null ? null : Parse(data);
    }

    internal static MultiPackIndex? Parse(byte[] data)
    {
        if (data.Length < HeaderLength + ObjectId.Length || !data.AsSpan(0, 4).SequenceEqual("MIDX"u8))
            return null;
        // Version 1, SHA-1, and no base layers (a non-zero base count only appears inside a chain).
        if (data[4] != 1 || data[5] != 1 || data[7] != 0)
            return null;
        int chunkCount = data[6];
        var packCount = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8));

        var chunks = ChunkTable.Read(data, HeaderLength, chunkCount, alignment: 4);
        if (
            chunks is null
            || !chunks.TryGetValue(PackNames, out var names)
            || !chunks.TryGetValue(Fanout, out var fanout)
            || !chunks.TryGetValue(Lookup, out var lookup)
            || !chunks.TryGetValue(Offsets, out var offsets)
            || fanout.Length != FanoutLength
        )
            return null;

        uint previous = 0;
        for (var i = 0; i < 256; i++)
        {
            var value = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(fanout.Offset + i * 4));
            if (value < previous)
                return null;
            previous = value;
        }
        if (previous > int.MaxValue)
            return null;
        var count = (int)previous;
        if ((long)lookup.Length != (long)count * ObjectId.Length || (long)offsets.Length != (long)count * 8)
            return null;

        var indexNames = new List<string>();
        var position = names.Offset;
        var end = names.Offset + names.Length;
        for (var i = 0u; i < packCount; i++)
        {
            var terminator = data.AsSpan(position, end - position).IndexOf((byte)0);
            if (terminator < 0)
                return null;
            var name = Encoding.UTF8.GetString(data, position, terminator);
            if (indexNames.Count > 0 && string.CompareOrdinal(indexNames[^1], name) >= 0)
                return null;
            indexNames.Add(name);
            position += terminator + 1;
        }

        var largeOffsets = chunks.TryGetValue(LargeOffsets, out var large)
            ? data.AsMemory(large.Offset, large.Length)
            : ReadOnlyMemory<byte>.Empty;
        return new MultiPackIndex(data, indexNames, count, fanout.Offset, lookup.Offset, offsets.Offset, largeOffsets);
    }

    // Older writers recorded .pack names; git matches either, so both map to the .idx file name.
    public string IndexName(int pack)
    {
        var name = IndexNames[pack];
        return name.EndsWith(".pack", StringComparison.Ordinal) ? name[..^5] + ".idx" : name;
    }

    public bool TryFind(ReadOnlySpan<byte> id, out int pack, out long offset)
    {
        var first = id[0];
        var low = first == 0 ? 0 : (int)BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_fanoutOffset + (first - 1) * 4));
        var high = (int)BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_fanoutOffset + first * 4)) - 1;
        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            var comparison = _data.AsSpan(_lookupOffset + middle * ObjectId.Length, ObjectId.Length).SequenceCompareTo(id);
            if (comparison == 0)
                return TryReadEntry(middle, out pack, out offset);
            if (comparison < 0)
                low = middle + 1;
            else
                high = middle - 1;
        }

        pack = -1;
        offset = 0;
        return false;
    }

    private bool TryReadEntry(int index, out int pack, out long offset)
    {
        var entry = _data.AsSpan(_offsetsOffset + index * 8, 8);
        var packId = BinaryPrimitives.ReadUInt32BigEndian(entry);
        var offset32 = BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
        if (packId >= (uint)IndexNames.Count)
            throw new InvalidDataException($"Multi-pack-index entry {index} names pack {packId} of {IndexNames.Count}.");

        pack = (int)packId;
        if (_largeOffsets.Length > 0 && (offset32 & LargeOffsetNeeded) != 0)
        {
            var slot = (int)(offset32 ^ LargeOffsetNeeded);
            if (slot >= _largeOffsets.Length / 8)
                throw new InvalidDataException($"Multi-pack-index entry {index} has a large offset out of range.");
            offset = (long)BinaryPrimitives.ReadUInt64BigEndian(_largeOffsets.Span[(slot * 8)..]);
        }
        else
        {
            offset = offset32;
        }
        return true;
    }
}
```

- [ ] **Step 4: Run the test to see the session gap**

Run: `tools/test.sh Darkraise.Tests.Git.MultiPackIndexTests`
Expected: 6 passed, 1 failed: `A_session_opens_only_the_pack_a_lookup_lands_in` (`Assert.Single()` sees 3 packs, because the session still opens every `.idx`).

- [ ] **Step 5: Confirm the session is F1's text**

Run (Grep tool, or from Git Bash):

```bash
grep -c -e 'private readonly HashSet<string> _knownIndexes = new(StringComparer.OrdinalIgnoreCase);' \
  -e 'if (obj is null && LoadNewPacks())' -e 'if (_knownIndexes.Contains(indexPath))' \
  -e 'foreach (var candidate in _packs)' src/Darkraise/Git/Objects/ObjectReadSession.cs
```

Expected: `4`. Anything else means F1's session differs from the text the next step edits: stop and report it.

- [ ] **Step 6: Route lookups through the multi-pack-index**

Make these six edits in `src/Darkraise/Git/Objects/ObjectReadSession.cs`.

(a) Replace this line:

```csharp
    private readonly HashSet<string> _knownIndexes = new(StringComparer.OrdinalIgnoreCase);
```

with:

```csharp
    private readonly HashSet<string> _knownIndexes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string PackDirectory, MultiPackIndex Index)> _multiPackIndexes = [];
    private readonly HashSet<string> _coveredIndexes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PackFile?> _coveredPacks = new(StringComparer.OrdinalIgnoreCase);
```

(b) In `TryRead`, replace:

```csharp
        if (!_packsLoaded)
        {
            LoadNewPacks();
            _packsLoaded = true;
        }

        obj = ReadFromPacks(id) ?? ReadLoose(id);
        // A repack since the last scan may have moved the object into a pack this session has not opened.
        if (obj is null && LoadNewPacks())
            obj = ReadFromPacks(id);
```

with:

```csharp
        if (!_packsLoaded)
        {
            LoadMultiPackIndexes();
            LoadNewPacks();
            _packsLoaded = true;
        }

        obj = ReadFromPacks(id) ?? ReadLoose(id);
        // A repack since the last scan may have moved the object into a pack this session has not opened.
        if (obj is null && RescanPacks())
            obj = ReadFromPacks(id);
```

(c) In `Dispose`, replace:

```csharp
        _packs.Clear();
        _cache.Clear();
```

with:

```csharp
        _packs.Clear();
        _multiPackIndexes.Clear();
        _coveredIndexes.Clear();
        _coveredPacks.Clear();
        _cache.Clear();
```

(d) In `TryLocate`, insert this block directly before the line `        foreach (var candidate in _packs)`:

```csharp
        foreach (var (packDirectory, index) in _multiPackIndexes)
        {
            if (
                index.TryFind(id, out var packNumber, out offset)
                && OpenCoveredPack(Path.Combine(packDirectory, index.IndexName(packNumber))) is { } covered
            )
            {
                _lastHit = covered;
                pack = covered;
                return true;
            }
        }

```

(e) In `LoadNewPacks`, replace:

```csharp
                if (_knownIndexes.Contains(indexPath))
                    continue;
```

with:

```csharp
                // A pack the multi-pack-index covers opens only when a lookup lands in it.
                if (_knownIndexes.Contains(indexPath) || _coveredIndexes.Contains(indexPath))
                    continue;
```

(f) Add these methods after `LoadNewPacks`, before the class's closing brace:

```csharp

    private void LoadMultiPackIndexes()
    {
        foreach (var directory in _database.Directories)
        {
            var packDirectory = Path.Combine(directory, "pack");
            var index = MultiPackIndex.TryRead(packDirectory);
            if (index is null)
                continue;
            _multiPackIndexes.Add((packDirectory, index));
            for (var i = 0; i < index.IndexNames.Count; i++)
                _coveredIndexes.Add(Path.Combine(packDirectory, index.IndexName(i)));
        }
    }

    // After a miss the multi-pack-index may name packs a repack replaced, so from here on every pack is
    // searched through its own .idx, exactly as when no multi-pack-index exists.
    private bool RescanPacks()
    {
        _multiPackIndexes.Clear();
        _coveredIndexes.Clear();
        return LoadNewPacks();
    }

    private PackFile? OpenCoveredPack(string indexPath)
    {
        if (!_coveredPacks.TryGetValue(indexPath, out var pack))
        {
            // A null result is remembered too: a pack the index names but a repack deleted stays a miss here.
            pack = PackFile.TryOpen(indexPath);
            _coveredPacks[indexPath] = pack;
            if (pack is not null)
            {
                _knownIndexes.Add(indexPath);
                _packs.Add(pack);
            }
        }
        return pack;
    }
```

With F1's text as confirmed in Step 5, the whole file now reads:

```csharp
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Git.Objects;

// Not thread-safe: one session serves one query batch on one thread.
public sealed class ObjectReadSession : IDisposable
{
    // git writes chains of at most 4095; anything longer is a corrupt pack or a reference-delta cycle.
    internal const int MaxDeltaChainLength = 10_000;

    private readonly ObjectDatabase _database;
    private readonly DeltaBaseCache _cache;
    private readonly List<PackFile> _packs = [];
    private readonly HashSet<string> _knownIndexes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string PackDirectory, MultiPackIndex Index)> _multiPackIndexes = [];
    private readonly HashSet<string> _coveredIndexes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PackFile?> _coveredPacks = new(StringComparer.OrdinalIgnoreCase);
    private PackFile? _lastHit;
    private bool _packsLoaded;
    private bool _disposed;

    internal ObjectReadSession(ObjectDatabase database, long deltaBaseCacheLimit)
    {
        _database = database;
        _cache = new DeltaBaseCache(deltaBaseCacheLimit);
    }

    internal DeltaBaseCache Cache => _cache;

    internal IReadOnlyList<PackFile> Packs => _packs;

    public bool TryRead(string sha, [NotNullWhen(true)] out GitObject? obj)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var id = ObjectId.Parse(sha);

        if (!_packsLoaded)
        {
            LoadMultiPackIndexes();
            LoadNewPacks();
            _packsLoaded = true;
        }

        obj = ReadFromPacks(id) ?? ReadLoose(id);
        // A repack since the last scan may have moved the object into a pack this session has not opened.
        if (obj is null && RescanPacks())
            obj = ReadFromPacks(id);
        if (obj is null)
            return false;

        ObjectId.Verify(id, obj.Type, obj.Content.Span);
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        foreach (var pack in _packs)
            pack.Dispose();
        _packs.Clear();
        _multiPackIndexes.Clear();
        _coveredIndexes.Clear();
        _coveredPacks.Clear();
        _cache.Clear();
        _lastHit = null;
    }

    private GitObject? ReadFromPacks(byte[] id)
    {
        if (!TryLocate(id, out var pack, out var offset))
            return null;
        var (type, data) = ReadPacked(pack, offset);
        return new GitObject(type, data);
    }

    private GitObject? ReadLoose(byte[] id)
    {
        var hex = ObjectId.ToHex(id);
        foreach (var directory in _database.Directories)
        {
            var loose = LooseObjectReader.TryRead(directory, hex);
            if (loose is not null)
                return loose;
        }
        return null;
    }

    private bool TryLocate(ReadOnlySpan<byte> id, [NotNullWhen(true)] out PackFile? pack, out long offset)
    {
        if (_lastHit is not null && _lastHit.TryFindOffset(id, out offset))
        {
            pack = _lastHit;
            return true;
        }

        foreach (var (packDirectory, index) in _multiPackIndexes)
        {
            if (
                index.TryFind(id, out var packNumber, out offset)
                && OpenCoveredPack(Path.Combine(packDirectory, index.IndexName(packNumber))) is { } covered
            )
            {
                _lastHit = covered;
                pack = covered;
                return true;
            }
        }

        foreach (var candidate in _packs)
        {
            if (candidate != _lastHit && candidate.TryFindOffset(id, out offset))
            {
                _lastHit = candidate;
                pack = candidate;
                return true;
            }
        }

        pack = null;
        offset = 0;
        return false;
    }

    private (GitObjectType Type, byte[] Data) ReadPacked(PackFile pack, long offset)
    {
        var pending = new Stack<(PackFile Pack, long Offset, PackEntryHeader Header)>();
        var currentPack = pack;
        var currentOffset = offset;
        GitObjectType type;
        byte[] data;

        while (true)
        {
            if (_cache.TryGet(currentPack, currentOffset, out type, out data))
                break;

            var header = currentPack.ReadHeader(currentOffset);
            if (!header.IsDelta)
            {
                type = (GitObjectType)header.Kind;
                data = currentPack.Inflate(header.DataOffset, header.Size);
                if (pending.Count > 0)
                    _cache.Add(currentPack, currentOffset, type, data);
                break;
            }

            pending.Push((currentPack, currentOffset, header));
            if (pending.Count > MaxDeltaChainLength)
                throw new InvalidDataException($"Delta chain in '{pack.PackPath}' is longer than {MaxDeltaChainLength}.");

            if (header.Kind == PackEntryKind.OffsetDelta)
            {
                currentOffset = header.BaseOffset;
            }
            else if (!TryLocate(header.BaseId, out currentPack, out currentOffset))
            {
                var loose =
                    ReadLoose(header.BaseId!)
                    ?? throw new InvalidDataException(
                        $"Delta base {ObjectId.ToHex(header.BaseId)} for '{pack.PackPath}' is missing."
                    );
                type = loose.Type;
                data = loose.Content.ToArray();
                break;
            }
        }

        while (pending.Count > 0)
        {
            var (entryPack, entryOffset, header) = pending.Pop();
            var delta = entryPack.Inflate(header.DataOffset, header.Size);
            data = DeltaApplier.Apply(data, delta);
            _cache.Add(entryPack, entryOffset, type, data);
        }

        return (type, data);
    }

    private bool LoadNewPacks()
    {
        var added = false;
        foreach (var directory in _database.Directories)
        {
            var packDirectory = Path.Combine(directory, "pack");
            if (!Directory.Exists(packDirectory))
                continue;

            foreach (var indexPath in Directory.EnumerateFiles(packDirectory, "*.idx"))
            {
                // A pack the multi-pack-index covers opens only when a lookup lands in it.
                if (_knownIndexes.Contains(indexPath) || _coveredIndexes.Contains(indexPath))
                    continue;
                // An index whose pack is missing stays unknown, so a later rescan can still pick it up.
                var pack = PackFile.TryOpen(indexPath);
                if (pack is null)
                    continue;
                _knownIndexes.Add(indexPath);
                _packs.Add(pack);
                added = true;
            }
        }
        return added;
    }

    private void LoadMultiPackIndexes()
    {
        foreach (var directory in _database.Directories)
        {
            var packDirectory = Path.Combine(directory, "pack");
            var index = MultiPackIndex.TryRead(packDirectory);
            if (index is null)
                continue;
            _multiPackIndexes.Add((packDirectory, index));
            for (var i = 0; i < index.IndexNames.Count; i++)
                _coveredIndexes.Add(Path.Combine(packDirectory, index.IndexName(i)));
        }
    }

    // After a miss the multi-pack-index may name packs a repack replaced, so from here on every pack is
    // searched through its own .idx, exactly as when no multi-pack-index exists.
    private bool RescanPacks()
    {
        _multiPackIndexes.Clear();
        _coveredIndexes.Clear();
        return LoadNewPacks();
    }

    private PackFile? OpenCoveredPack(string indexPath)
    {
        if (!_coveredPacks.TryGetValue(indexPath, out var pack))
        {
            // A null result is remembered too: a pack the index names but a repack deleted stays a miss here.
            pack = PackFile.TryOpen(indexPath);
            _coveredPacks[indexPath] = pack;
            if (pack is not null)
            {
                _knownIndexes.Add(indexPath);
                _packs.Add(pack);
            }
        }
        return pack;
    }
}
```

- [ ] **Step 7: Run the tests to verify they pass**

Run: `tools/test.sh Darkraise.Tests.Git.MultiPackIndexTests`
Expected: PASS, 7 tests.

Run: `tools/test.sh Darkraise.Tests.Git`
Expected: 0 failed (F0's and F1's tests plus Tasks 1-4; 1 skipped, F0's benchmark).

- [ ] **Step 8: Commit**

```bash
csharpier format src/Darkraise/Git/Objects/MultiPackIndex.cs src/Darkraise/Git/Objects/ObjectReadSession.cs tests/Darkraise.Tests/Git/MultiPackIndexTests.cs
git add src/Darkraise/Git/Objects/MultiPackIndex.cs src/Darkraise/Git/Objects/ObjectReadSession.cs tests/Darkraise.Tests/Git/MultiPackIndexTests.cs
git commit -m "feat(git): find objects through a multi-pack-index"
```

---

### Task 5: History walker

**Files:**
- Create: `src/Darkraise/Git/Objects/ShallowFile.cs`
- Create: `src/Darkraise/Git/Log/HistoryWalker.cs`
- Test: `tests/Darkraise.Tests/Git/HistoryWalkerTests.cs`

**Interfaces:**
- Consumes: `CommitObjectParser`, `CommitHeader` (Task 1); `SharedFile`, `CommitGraph` (Task 3); `ObjectReadSession`, `ObjectDatabase`, `GitObject`, `ObjectId`, `CatFileOracle.LayoutAsync` (F1); `CommitInfo`, `RepositoryLayout`, `GitTestEnvironment` (F0)
- Produces: `ShallowFile`, `ManagedHistoryUnavailableException`, `HistoryNode`, `HistoryWalker` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

The order rules are git's (see Assumptions, "Order algorithm"). The four hand-traced cases below pin each rule; Tasks 7 and 8 check the whole walk against git.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/HistoryWalkerTests.cs`:

```csharp
using Darkraise.Git.Log;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class HistoryWalkerTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private static HistoryNode N(string sha, ulong date, params string[] parents) => new(sha, parents, date);

    private static string[] Order(IReadOnlyList<HistoryNode> starts, params HistoryNode[] others)
    {
        var nodes = starts.Concat(others).ToDictionary(node => node.Sha);
        return HistoryWalker.TopologicalOrder(starts, nodes).Select(node => node.Sha).ToArray();
    }

    [Fact]
    public void Starting_commits_come_newest_first_and_equal_dates_keep_their_order()
    {
        Assert.Equal(new[] { "b", "c", "a" }, Order([N("a", 5), N("b", 7), N("c", 7)]));
    }

    [Fact]
    public void A_merge_shows_its_last_parent_line_first()
    {
        var order = Order([N("m", 9, "p1", "p2")], N("p1", 5, "base"), N("p2", 6, "base"), N("base", 1));

        Assert.Equal(new[] { "m", "p2", "p1", "base" }, order);
    }

    [Fact]
    public void A_start_another_start_reaches_waits_for_its_children()
    {
        Assert.Equal(new[] { "x", "y" }, Order([N("x", 10, "y"), N("y", 20)]));
    }

    [Fact]
    public void A_parent_listed_twice_is_emitted_once()
    {
        Assert.Equal(new[] { "c", "p" }, Order([N("c", 2, "p", "p")], N("p", 1)));
    }

    [Fact]
    public async Task Starting_tags_peel_and_starting_trees_are_skipped()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        var second = await _environment.CommitFileAsync(repository, "a.txt", "2", "two");
        await _environment.GitAsync(repository, "tag", "-a", "inner", "-m", "inner", first);
        await _environment.GitAsync(repository, "tag", "-a", "outer", "-m", "outer", "inner");
        var outer = await _environment.GitAsync(repository, "rev-parse", "outer");
        var tree = await _environment.GitAsync(repository, "rev-parse", "HEAD^{tree}");
        var database = ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));
        using var session = database.OpenSession();

        var order = HistoryWalker.Walk(session, null, null, [tree, outer, second], default);

        Assert.Equal(new[] { second, first }, order.Select(node => node.Sha));
        Assert.All(order, node => Assert.NotNull(node.Info));
    }

    [Fact]
    public async Task A_missing_object_makes_the_managed_reader_unavailable()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        var database = ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));
        using var session = database.OpenSession();

        Assert.Throws<ManagedHistoryUnavailableException>(() =>
            HistoryWalker.Walk(session, null, null, [new string('a', 40)], default)
        );
    }

    [Fact]
    public async Task The_shallow_file_lists_boundary_commits()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await CatFileOracle.LayoutAsync(_environment, repository);
        var shallow = Path.Combine(repository, ".git", "shallow");

        Assert.Null(ShallowFile.Read(layout));
        await File.WriteAllTextAsync(shallow, new string('A', 40) + "\n" + new string('b', 40) + " trailing\n");
        Assert.Equal(new[] { new string('a', 40), new string('b', 40) }, ShallowFile.Read(layout)!.Order());
        await File.WriteAllTextAsync(shallow, "not a commit\n");
        Assert.Throws<InvalidDataException>(() => ShallowFile.Read(layout));
        // git does not strip a byte-order mark, and its 1024-byte line buffer would split a longer line.
        await File.WriteAllBytesAsync(
            shallow,
            [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.ASCII.GetBytes(new string('a', 40) + "\n")]
        );
        Assert.Throws<InvalidDataException>(() => ShallowFile.Read(layout));
        await File.WriteAllTextAsync(shallow, new string('a', 40) + new string(' ', 983) + "\n");
        Assert.Throws<InvalidDataException>(() => ShallowFile.Read(layout));
        await File.WriteAllTextAsync(shallow, "");
        Assert.Empty(ShallowFile.Read(layout)!);
    }

    public void Dispose() => _environment.Dispose();
}
```

Traces: in `A_merge_shows_its_last_parent_line_first`, `m` starts at indegree 1, `p1` and `p2` at 2, `base` at 3. Popping `m` drops `p1` to 1 (pushed) then `p2` to 1 (pushed on top), so `p2` pops next and drops `base` to 2; `p1` then drops it to 1, so `base` comes last. In `A_start_another_start_reaches_waits_for_its_children`, `y` is newer but has a child in the set, so only `x` starts the stack.

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.HistoryWalkerTests`
Expected: build fails with CS0246 (`HistoryNode` could not be found).

- [ ] **Step 3: Write the shallow-file reader**

Create `src/Darkraise/Git/Objects/ShallowFile.cs`:

```csharp
using System.Text;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Objects;

internal static class ShallowFile
{
    // git reads the file with fgets into a 1024-byte buffer, so a longer line splits into several lines.
    private const int MaxLineLength = 1022;

    // The commits whose parents a shallow clone cut, from <common dir>/shallow; null when the repository is
    // not shallow. Like git, only the first 40 bytes of a line are read. InvalidDataException for anything git
    // would reject (including a byte-order mark) or read differently (a line longer than git's buffer).
    public static HashSet<string>? Read(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var path = Path.Combine(layout.CommonDir, "shallow");
        var bytes = SharedFile.ReadAll(path);
        if (bytes is null)
            return null;

        var commits = new HashSet<string>(StringComparer.Ordinal);
        var position = 0;
        while (position < bytes.Length)
        {
            var newline = Array.IndexOf(bytes, (byte)'\n', position);
            var end = newline < 0 ? bytes.Length : newline;
            var line = bytes.AsSpan(position, end - position);
            if (line.Length > MaxLineLength || line.Length < ObjectId.HexLength || !IsHex(line[..ObjectId.HexLength]))
                throw new InvalidDataException($"Bad shallow line in '{path}': '{Encoding.Latin1.GetString(line)}'.");
            commits.Add(Encoding.ASCII.GetString(line[..ObjectId.HexLength]).ToLowerInvariant());
            position = end + 1;
        }
        return commits;
    }

    private static bool IsHex(ReadOnlySpan<byte> digits)
    {
        foreach (var digit in digits)
        {
            if (!char.IsAsciiHexDigit((char)digit))
                return false;
        }
        return true;
    }
}
```

- [ ] **Step 4: Write the walker**

Create `src/Darkraise/Git/Log/HistoryWalker.cs`:

```csharp
using Darkraise.Git.Objects;

namespace Darkraise.Git.Log;

// Thrown before the first commit is produced when the managed reader cannot reproduce git for this
// repository or query; GitHistory then reads the history through git instead.
internal sealed class ManagedHistoryUnavailableException(string message) : Exception(message);

internal sealed class HistoryNode(string sha, string[] parents, ulong date)
{
    public string Sha { get; } = sha;

    public string[] Parents { get; } = parents;

    // The committer timestamp git sorts the starting commits by.
    public ulong Date { get; } = date;

    // Set when the walk already parsed the commit object (no commit-graph entry), so it is not read twice.
    public CommitInfo? Info { get; init; }

    internal int Indegree { get; set; }
}

internal static class HistoryWalker
{
    private const int MaxTagDepth = 1000;

    // Every commit reachable from the starting objects, in git log --topo-order's order.
    public static List<HistoryNode> Walk(
        ObjectReadSession session,
        CommitGraph? graph,
        HashSet<string>? shallow,
        IReadOnlyList<string> startObjects,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(startObjects);

        var loader = new NodeLoader(session, graph, shallow);
        var starts = new List<HistoryNode>();
        var seen = new HashSet<HistoryNode>(ReferenceEqualityComparer.Instance);
        foreach (var sha in startObjects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var start = loader.Peel(sha);
            if (start is not null && seen.Add(start))
                starts.Add(start);
        }

        var pending = new Stack<HistoryNode>(starts);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            foreach (var parent in node.Parents)
            {
                if (loader.Nodes.ContainsKey(parent))
                    continue;
                pending.Push(loader.Load(parent));
                if ((loader.Nodes.Count & 1023) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
            }
        }

        return TopologicalOrder(starts, loader.Nodes, cancellationToken);
    }

    // git's sort_in_topological_order in REV_SORT_IN_GRAPH_ORDER over the whole reachable set. The starting
    // commits are first sorted by date with a stable sort (prepare_revision_walk); those no other commit
    // reaches become the initial LIFO stack, the first one on top; a parent is pushed when its last child
    // has been emitted, parents in their recorded order. git's incremental walk over a commit-graph emits
    // the same order, because it pushes the same parents at the same moments.
    internal static List<HistoryNode> TopologicalOrder(
        IReadOnlyList<HistoryNode> starts,
        IReadOnlyDictionary<string, HistoryNode> nodes,
        CancellationToken cancellationToken = default
    )
    {
        foreach (var node in nodes.Values)
            node.Indegree = 1;
        foreach (var node in nodes.Values)
        {
            foreach (var parent in node.Parents)
            {
                if (nodes.TryGetValue(parent, out var target) && target.Indegree > 0)
                    target.Indegree++;
            }
        }

        var stack = starts.OrderByDescending(node => node.Date).Where(node => node.Indegree == 1).ToList();
        stack.Reverse();

        var order = new List<HistoryNode>(nodes.Count);
        while (stack.Count > 0)
        {
            if ((order.Count & 1023) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var node = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            foreach (var parent in node.Parents)
            {
                if (!nodes.TryGetValue(parent, out var target) || target.Indegree == 0)
                    continue;
                if (--target.Indegree == 1)
                    stack.Add(target);
            }
            node.Indegree = 0;
            order.Add(node);
        }
        return order;
    }

    private sealed class NodeLoader(ObjectReadSession session, CommitGraph? graph, HashSet<string>? shallow)
    {
        private readonly List<int> _parentPositions = [];

        public Dictionary<string, HistoryNode> Nodes { get; } = new(StringComparer.Ordinal);

        // A starting object: tags peel to what they point at, and git skips a start that is not a commit.
        public HistoryNode? Peel(string sha)
        {
            for (var depth = 0; depth < MaxTagDepth; depth++)
            {
                if (Nodes.TryGetValue(sha, out var known))
                    return known;
                if (graph is not null && graph.TryFind(ObjectId.Parse(sha), out var position))
                    return FromGraph(sha, position);

                var obj = Read(sha);
                switch (obj.Type)
                {
                    case GitObjectType.Commit:
                        return FromObject(sha, obj);
                    case GitObjectType.Tag:
                        sha = TagTarget(sha, obj.Content.Span);
                        break;
                    default:
                        return null;
                }
            }
            throw new InvalidDataException($"Tag chain from {sha} is deeper than {MaxTagDepth}.");
        }

        public HistoryNode Load(string sha)
        {
            if (graph is not null && graph.TryFind(ObjectId.Parse(sha), out var position))
                return FromGraph(sha, position);

            var obj = Read(sha);
            if (obj.Type != GitObjectType.Commit)
                throw new InvalidDataException($"Parent {sha} is a {obj.Type}, not a commit.");
            return FromObject(sha, obj);
        }

        private HistoryNode FromGraph(string sha, int position)
        {
            graph!.GetParents(position, _parentPositions);
            var parents = new string[_parentPositions.Count];
            for (var i = 0; i < parents.Length; i++)
                parents[i] = graph.Sha(_parentPositions[i]);

            var node = new HistoryNode(sha, parents, graph.CommitDate(position));
            Nodes.Add(sha, node);
            return node;
        }

        private HistoryNode FromObject(string sha, GitObject obj)
        {
            var content = obj.Content.Span;
            var header = CommitObjectParser.ParseHeader(sha, content);
            var parsed = CommitObjectParser.Parse(sha, content);
            // A shallow clone's boundary commits are read as roots, exactly as git's shallow graft does.
            var parents = shallow is not null && shallow.Contains(sha) ? [] : header.Parents;
            var node = new HistoryNode(sha, parents, header.CommitDate)
            {
                Info = new CommitInfo(
                    sha,
                    parents,
                    parsed.Author,
                    parsed.Committer,
                    CommitObjectParser.ExtractSubject(parsed.Message)
                ),
            };
            Nodes.Add(sha, node);
            return node;
        }

        private GitObject Read(string sha)
        {
            if (!session.TryRead(sha, out var obj))
                throw new ManagedHistoryUnavailableException($"Object {sha} is not in the object store.");
            return obj;
        }

        private static string TagTarget(string sha, ReadOnlySpan<byte> content)
        {
            if (
                content.Length <= 7 + ObjectId.HexLength
                || !content.StartsWith("object "u8)
                || content[7 + ObjectId.HexLength] != (byte)'\n'
            )
                throw new InvalidDataException($"Tag {sha} has no object line.");
            var target = System.Text.Encoding.ASCII.GetString(content.Slice(7, ObjectId.HexLength));
            if (!target.All(char.IsAsciiHexDigit))
                throw new InvalidDataException($"Tag {sha} has a malformed object line.");
            return target.ToLowerInvariant();
        }
    }
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.HistoryWalkerTests`
Expected: PASS, 7 tests.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Objects/ShallowFile.cs src/Darkraise/Git/Log/HistoryWalker.cs tests/Darkraise.Tests/Git/HistoryWalkerTests.cs
git add src/Darkraise/Git/Objects/ShallowFile.cs src/Darkraise/Git/Log/HistoryWalker.cs tests/Darkraise.Tests/Git/HistoryWalkerTests.cs
git commit -m "feat(git): walk history in git's topo order"
```

---

### Task 6: GitHistory and the cross-check harness

**Files:**
- Create: `src/Darkraise/Git/Log/GitHistory.cs`
- Create: `tests/Darkraise.Tests/Git/CrossCheck/CrossCheckHarness.cs`
- Test: `tests/Darkraise.Tests/Git/GitHistoryTests.cs`

**Interfaces:**
- Consumes: `CommitObjectParser` (Task 1); `Mailmap` (Task 2); `CommitGraph` (Task 3); `ShallowFile`, `HistoryWalker`, `HistoryNode`, `ManagedHistoryUnavailableException` (Task 5); `SyntheticHistory` (Task 1); `ObjectDatabase`, `ObjectStoreSupport`, `ObjectId`, `ObjectFixtures` (F1); `GitRunner`, `GitInvocation`, `GitCommandException`, `RepositoryLayout`, `RepositoryLocator`, `RefStore`, `RefSnapshot`, `LogQuery`, `CommitInfo`, `GitLog` (F0)
- Produces: `LogSource`, `GitHistory`, `CrossCheckHarness` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

`GitHistory.ReadAsync` defaults to the managed reader (program contract F2). The app's switch from `GitLog` is plan A8's; nothing in Sourced changes here.

- [ ] **Step 1: Add the cross-check harness**

The harness compares the managed reader with `git log` on exactly the fields the spec's exit criteria name. Create `tests/Darkraise.Tests/Git/CrossCheck/CrossCheckHarness.cs`:

```csharp
using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;

namespace Darkraise.Tests.Git.CrossCheck;

// Compares the managed reader with git log on the fields the spec's exit criteria name: the ordered commit
// set, parents, author and committer identity after mailmap, timestamps and subjects.
internal static class CrossCheckHarness
{
    internal const string Format = "%H%n%P%n%aN%n%aE%n%aI%n%cN%n%cE%n%cI%n%s";

    public static async Task<RepositoryLayout> LayoutAsync(GitTestEnvironment environment, string path)
    {
        var open = await RepositoryLocator.OpenAsync(environment.Runner, path);
        Assert.True(open.Success, open.Message);
        return open.Layout;
    }

    public static async Task<LogQuery> QueryAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string>? revisions,
        int? maxCount
    )
    {
        if (revisions is not null)
            return new LogQuery(revisions, maxCount);
        var refs = await RefStore.ReadAsync(runner, layout);
        return LogQuery.AllRefs(refs) with { MaxCount = maxCount };
    }

    public static async Task<List<string>> GitRecordsAsync(GitRunner runner, RepositoryLayout layout, LogQuery query)
    {
        if (query.Revisions.Count == 0)
            return [];

        var arguments = new List<string> { "log", "--topo-order", "--no-show-signature", "-z", "--format=" + Format };
        if (query.MaxCount is { } maxCount)
            arguments.Add("--max-count=" + maxCount.ToString(CultureInfo.InvariantCulture));
        arguments.AddRange(query.Revisions);
        arguments.Add("--");

        var result = await runner.RunAsync(new GitInvocation(layout.CommandDirectory, arguments));
        Assert.True(result.Success, result.StandardError);
        return Encoding.UTF8.GetString(result.StandardOutput).Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    public static async Task<List<string>> ManagedRecordsAsync(GitRunner runner, RepositoryLayout layout, LogQuery query)
    {
        var records = new List<string>();
        await foreach (var commit in GitHistory.ReadManagedAsync(runner, layout, query))
            records.Add(FormatRecord(commit));
        return records;
    }

    public static string FormatRecord(CommitInfo commit) =>
        string.Join(
            '\n',
            commit.Sha,
            string.Join(' ', commit.Parents),
            commit.Author.Name,
            commit.Author.Email,
            Iso(commit.Author.When),
            commit.Committer.Name,
            commit.Committer.Email,
            Iso(commit.Committer.When),
            commit.Subject
        );

    // git's %aI: strict ISO 8601, with Z for a zero offset.
    public static string Iso(DateTimeOffset when) =>
        when.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)
        + (when.Offset == TimeSpan.Zero ? "Z" : when.ToString("zzz", CultureInfo.InvariantCulture));

    // Asserts the managed reader is chosen and produces git's records exactly; returns git's records.
    public static async Task<List<string>> AssertManagedMatchesGitAsync(
        GitTestEnvironment environment,
        string repository,
        IReadOnlyList<string>? revisions = null,
        int? maxCount = null
    )
    {
        var layout = await LayoutAsync(environment, repository);
        var query = await QueryAsync(environment.Runner, layout, revisions, maxCount);
        var reason = GitHistory.UnsupportedReason(layout, query);
        Assert.True(reason is null, $"the managed reader was not chosen: {reason}");

        var git = await GitRecordsAsync(environment.Runner, layout, query);
        var managed = await ManagedRecordsAsync(environment.Runner, layout, query);
        AssertSameRecords(git, managed);
        return git;
    }

    public static void AssertSameRecords(IReadOnlyList<string> git, IReadOnlyList<string> managed)
    {
        for (var i = 0; i < Math.Min(git.Count, managed.Count); i++)
        {
            if (git[i] != managed[i])
                Assert.Fail($"record {i} differs\n--- git\n{git[i]}\n--- managed\n{managed[i]}");
        }
        Assert.Equal(git.Count, managed.Count);
    }
}
```

- [ ] **Step 2: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitHistoryTests.cs`:

```csharp
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

public sealed class GitHistoryTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<(string Repository, RepositoryLayout Layout)> CreateAsync(
        string name = "repo",
        params string[] initArguments
    )
    {
        var repository = await _environment.InitRepositoryAsync(name, initArguments);
        await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        await _environment.CommitFileAsync(repository, "a.txt", "2", "two");
        return (repository, await CrossCheckHarness.LayoutAsync(_environment, repository));
    }

    private async Task<List<string>> ReadAsync(RepositoryLayout layout, LogQuery query, LogSource preferred = LogSource.Managed)
    {
        var records = new List<string>();
        await foreach (var commit in GitHistory.ReadAsync(_environment.Runner, layout, query, preferred))
            records.Add(CrossCheckHarness.FormatRecord(commit));
        return records;
    }

    [Theory]
    [InlineData("--branches")]
    [InlineData("--remotes")]
    [InlineData("--tags")]
    [InlineData("HEAD")]
    [InlineData("refs/heads/main")]
    [InlineData("refs/remotes/origin/feature/x")]
    [InlineData("0123456789abcdef0123456789ABCDEF01234567")]
    public void Supported_revisions(string revision)
    {
        Assert.True(GitHistory.IsSupportedRevision(revision));
    }

    [Theory]
    [InlineData("main")]
    [InlineData("--all")]
    [InlineData("HEAD~1")]
    [InlineData("^HEAD")]
    [InlineData("main..HEAD")]
    [InlineData("refs/heads/a..b")]
    [InlineData("@{-1}")]
    [InlineData("refs/")]
    [InlineData("refs/heads/x.lock")]
    [InlineData("refs/heads/with space")]
    [InlineData("0123456789abcdef")]
    [InlineData("refs/heads/.hidden")]
    [InlineData("refs/heads/a.lock/child")]
    [InlineData("refs/heads/tab\there")]
    public void Unsupported_revisions(string revision)
    {
        Assert.False(GitHistory.IsSupportedRevision(revision));
    }

    [Fact]
    public async Task Plain_queries_resolve_to_the_managed_reader()
    {
        var (_, layout) = await CreateAsync();

        Assert.Equal(
            LogSource.Managed,
            GitHistory.Resolve(layout, new LogQuery(["--branches", "--remotes", "--tags", "HEAD"]), LogSource.Managed)
        );
        Assert.Equal(LogSource.Managed, GitHistory.Resolve(layout, new LogQuery(["HEAD"], MaxCount: 5), LogSource.Managed));
        Assert.Equal(LogSource.Git, GitHistory.Resolve(layout, new LogQuery(["HEAD"]), LogSource.Git));
        Assert.Equal(LogSource.Git, GitHistory.Resolve(layout, new LogQuery(["main"]), LogSource.Managed));
    }

    [Fact]
    public async Task Repositories_the_object_store_cannot_serve_resolve_to_git()
    {
        var (source, _) = await CreateAsync();
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--bare", source, "bare.git");
        var bare = await CrossCheckHarness.LayoutAsync(_environment, Path.Combine(_environment.Root, "bare.git"));
        var (_, reftable) = await CreateAsync("reftable", "--ref-format=reftable");
        var (_, sha256) = await CreateAsync("sha256", "--object-format=sha256");
        var query = new LogQuery(["HEAD"]);

        Assert.Equal(LogSource.Git, GitHistory.Resolve(bare, query, LogSource.Managed));
        Assert.Equal(LogSource.Git, GitHistory.Resolve(reftable, query, LogSource.Managed));
        Assert.Equal(LogSource.Git, GitHistory.Resolve(sha256, query, LogSource.Managed));
        Assert.Equal(2, (await ReadAsync(sha256, query)).Count);
    }

    [Fact]
    public async Task Empty_revisions_yield_nothing()
    {
        var (_, layout) = await CreateAsync();

        Assert.Empty(await ReadAsync(layout, new LogQuery([])));
    }

    [Fact]
    public async Task A_malformed_shallow_file_sends_the_read_to_git()
    {
        var (repository, layout) = await CreateAsync();
        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "shallow"), "not a commit\n");

        // The managed walk rejects the file before producing anything, so git log runs and reports the error.
        var error = await Assert.ThrowsAsync<GitCommandException>(() => ReadAsync(layout, new LogQuery(["HEAD"])));
        Assert.Contains("shallow", error.Result.StandardError);
    }

    [Fact]
    public async Task An_unborn_head_sends_the_read_to_git()
    {
        var repository = await _environment.InitRepositoryAsync("empty");
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);

        await Assert.ThrowsAsync<GitCommandException>(() => ReadAsync(layout, new LogQuery(["HEAD"])));
    }

    [Fact]
    public async Task A_repack_between_batches_does_not_disturb_the_stream()
    {
        var repository = await _environment.InitRepositoryAsync("batches");
        await SyntheticHistory.ImportAsync(_environment, repository, SyntheticHistory.MainLineScript(1200));
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var query = new LogQuery(["HEAD"]);
        var oldPacks = ObjectFixtures.IndexPaths(repository);

        // ReadManagedAsync, not ReadAsync: a fallback to git must not hide a managed failure here.
        var records = new List<string>();
        await foreach (var commit in GitHistory.ReadManagedAsync(_environment.Runner, layout, query))
        {
            records.Add(CrossCheckHarness.FormatRecord(commit));
            // The first batch is complete and its session disposed, so nothing holds the old pack.
            if (records.Count == GitHistory.FirstBatchSize)
            {
                foreach (var index in oldPacks)
                {
                    using var exclusive = new FileStream(
                        Path.ChangeExtension(index, ".pack"),
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.None
                    );
                }
                await _environment.GitAsync(repository, "repack", "-adfq");
            }
        }

        Assert.DoesNotContain(ObjectFixtures.IndexPaths(repository), oldPacks.Contains);
        CrossCheckHarness.AssertSameRecords(await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query), records);
    }

    // 1,200 older commits in a pack with a version-1 index, which git reads and F1's reader rejects, then 800
    // newer commits in a normal pack, and a commit-graph: the walk succeeds from the graph alone, and only
    // reading commit objects fails.
    private async Task<RepositoryLayout> CreateVersionOneIndexRepositoryAsync(bool multiPackIndex)
    {
        var repository = await _environment.InitRepositoryAsync("v1-index");
        await SyntheticHistory.ImportAsync(_environment, repository, SyntheticHistory.MainLineScript(1200));
        await _environment.GitAsync(repository, "-c", "pack.indexVersion=1", "repack", "-adfq");
        var later = new System.Text.StringBuilder();
        for (var i = 1; i <= 800; i++)
        {
            later.Append($"commit refs/heads/main\nmark :{i}\n");
            later.Append($"committer Bench <bench@example.invalid> {1_800_000_000 + i} +0000\n");
            later.Append($"data <<EOF\nlater {i}\nEOF\n");
            later.Append(i == 1 ? "from refs/heads/main^0\n\n" : $"from :{i - 1}\n\n");
        }
        await SyntheticHistory.ImportAsync(_environment, repository, System.Text.Encoding.ASCII.GetBytes(later.ToString()));
        if (multiPackIndex)
            await _environment.GitAsync(repository, "multi-pack-index", "write");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        return await CrossCheckHarness.LayoutAsync(_environment, repository);
    }

    [Fact]
    public async Task A_first_batch_the_reader_rejects_is_read_through_git()
    {
        var layout = await CreateVersionOneIndexRepositoryAsync(multiPackIndex: false);
        var query = new LogQuery(["HEAD"]);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            CrossCheckHarness.ManagedRecordsAsync(_environment.Runner, layout, query)
        );
        var records = await ReadAsync(layout, query);

        Assert.Equal(2000, records.Count);
        CrossCheckHarness.AssertSameRecords(await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query), records);
    }

    [Fact]
    public async Task A_later_batch_the_reader_rejects_continues_from_git_without_repeats()
    {
        // The multi-pack-index keeps the old pack closed until the second batch reaches its commits.
        var layout = await CreateVersionOneIndexRepositoryAsync(multiPackIndex: true);
        var query = new LogQuery(["HEAD"]);
        var managed = 0;
        var error = await Record.ExceptionAsync(async () =>
        {
            await foreach (var _ in GitHistory.ReadManagedAsync(_environment.Runner, layout, query))
                managed++;
        });
        Assert.IsType<InvalidDataException>(error);
        Assert.Equal(GitHistory.FirstBatchSize, managed);

        var records = await ReadAsync(layout, query);

        CrossCheckHarness.AssertSameRecords(await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query), records);
    }

    [Fact]
    public async Task Cancelling_between_commits_stops_the_stream()
    {
        var repository = await _environment.InitRepositoryAsync("cancel");
        await SyntheticHistory.ImportAsync(_environment, repository, SyntheticHistory.MainLineScript(50));
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        using var cancellation = new CancellationTokenSource();
        var commits = GitHistory
            .ReadAsync(_environment.Runner, layout, new LogQuery(["HEAD"]), cancellationToken: cancellation.Token)
            .GetAsyncEnumerator();
        try
        {
            Assert.True(await commits.MoveNextAsync());
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await commits.MoveNextAsync());
        }
        finally
        {
            await commits.DisposeAsync();
        }
    }

    public void Dispose() => _environment.Dispose();
}
```

`A_repack_between_batches_does_not_disturb_the_stream` writes a commit-graph so the emitted batches read commit objects (without one, the walk already parsed them all). At the pause after the first batch it opens every pack with `FileShare.None`, which only succeeds when no session holds it, then repacks and checks the rest of the managed stream against git. The two version-1-index tests make a batch fail after a successful walk (git reads such an index, F1's reader rejects it): without a multi-pack-index the first batch fails and git supplies everything; with one, the first 500 commits come from the managed reader and git supplies the rest with no repeats.

- [ ] **Step 3: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitHistoryTests`
Expected: build fails with CS0103 (`GitHistory` does not exist in the current context) and CS0246 (`LogSource` could not be found).

- [ ] **Step 4: Write the implementation**

Create `src/Darkraise/Git/Log/GitHistory.cs`:

```csharp
using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Objects;
using Darkraise.Git.Refs;

namespace Darkraise.Git.Log;

public enum LogSource
{
    Git,
    Managed,
}

public static class GitHistory
{
    // The first batch matches the app's 500-row append so the first screen arrives quickly; later batches
    // are larger because each one reopens the pack files.
    internal const int FirstBatchSize = 500;
    internal const int BatchSize = 5000;

    private static readonly Comparer<byte[]> ByteOrder = Comparer<byte[]>.Create((x, y) => x.AsSpan().SequenceCompareTo(y));

    // Reads config files and object directories: call it off the UI thread.
    public static LogSource Resolve(RepositoryLayout layout, LogQuery query, LogSource preferred)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(query);

        return preferred == LogSource.Managed && UnsupportedReason(layout, query) is null ? LogSource.Managed : LogSource.Git;
    }

    // The managed reader when Resolve allows it and the walk succeeds, otherwise git log. If a later batch
    // fails, the stream continues from git log after the commits already produced, so the output is always
    // git's sequence.
    public static async IAsyncEnumerable<CommitInfo> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        LogSource preferred = LogSource.Managed,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(query);

        ManagedHistory? history = null;
        if (query.Revisions.Count > 0 && preferred == LogSource.Managed)
        {
            try
            {
                // The support checks read files, so even they stay off the caller's thread.
                history = await Task.Run(() => PrepareAsync(runner, layout, query, cancellationToken), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception exception) when (IsFallbackReason(exception))
            {
                history = null;
            }
        }

        if (history is null)
        {
            await foreach (var commit in GitLog.ReadAsync(runner, layout, query, cancellationToken).ConfigureAwait(false))
                yield return commit;
            yield break;
        }

        var produced = 0;
        var failed = false;
        var managed = history.ReadAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
        try
        {
            while (true)
            {
                try
                {
                    if (!await managed.MoveNextAsync().ConfigureAwait(false))
                        break;
                }
                catch (Exception exception) when (IsFallbackReason(exception))
                {
                    failed = true;
                    break;
                }
                produced++;
                yield return managed.Current;
            }
        }
        finally
        {
            await managed.DisposeAsync().ConfigureAwait(false);
        }

        if (!failed)
            yield break;

        // git emits the same sequence, so skip what was already produced, checking that each skipped commit
        // is the one produced at that position.
        var skipped = 0;
        await foreach (var commit in GitLog.ReadAsync(runner, layout, query, cancellationToken).ConfigureAwait(false))
        {
            if (skipped < produced)
            {
                if (commit.Sha != history.ShaAt(skipped))
                {
                    throw new InvalidDataException(
                        $"git log has {commit.Sha} at position {skipped} where the managed reader produced {history.ShaAt(skipped)}; the history changed while it was read."
                    );
                }
                skipped++;
                continue;
            }
            yield return commit;
        }

        if (skipped < produced)
        {
            throw new InvalidDataException(
                $"git log returned {skipped} commits where the managed reader had already produced {produced}; the history changed while it was read."
            );
        }
    }

    // The managed path alone, for the cross-check harness: throws where ReadAsync would fall back to git.
    internal static async IAsyncEnumerable<CommitInfo> ReadManagedAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        if (query.Revisions.Count == 0)
            yield break;

        var history = await Task.Run(() => PrepareAsync(runner, layout, query, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        await foreach (var commit in history.ReadAsync(cancellationToken).ConfigureAwait(false))
            yield return commit;
    }

    internal static string? UnsupportedReason(RepositoryLayout layout, LogQuery query)
    {
        // A query that sets anything beyond Revisions and MaxCount (a filter a later plan adds to LogQuery)
        // is not equal to this rebuilt copy, so it goes to git until the walker implements that filter.
        if (query != new LogQuery(query.Revisions, query.MaxCount))
            return "the query uses filters the managed reader does not implement";
        // git reads HEAD:.mailmap in a bare repository, a blob this reader does not load.
        if (layout.IsBare)
            return "bare repository";
        ObjectStoreUnsupportedReason store;
        try
        {
            store = ObjectStoreSupport.Check(layout);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"object store unreadable: {exception.Message}";
        }
        if (store != ObjectStoreUnsupportedReason.None)
            return $"object store: {store}";
        foreach (var revision in query.Revisions)
        {
            if (!IsSupportedRevision(revision))
                return $"revision '{revision}'";
        }
        return null;
    }

    internal static async Task<ManagedHistory> PrepareAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        CancellationToken cancellationToken
    )
    {
        var reason = UnsupportedReason(layout, query);
        if (reason is not null)
            throw new ManagedHistoryUnavailableException(reason);

        var refs = await RefStore.ReadAsync(runner, layout, cancellationToken).ConfigureAwait(false);
        var starts = StartObjects(refs, query.Revisions);
        var database = ObjectDatabase.Open(layout);
        var settings = ReadMailmapSettingsAsync(runner, layout, cancellationToken);
        var walk = Task.Run(() => Walk(layout, database, starts, cancellationToken), cancellationToken);
        await Task.WhenAll(settings, walk).ConfigureAwait(false);

        var (mailmapFile, hasMailmapBlob) = await settings.ConfigureAwait(false);
        if (hasMailmapBlob)
            throw new ManagedHistoryUnavailableException("mailmap.blob is configured");

        var order = await walk.ConfigureAwait(false);
        if (query.MaxCount is int maxCount && maxCount >= 0 && order.Count > maxCount)
            order.RemoveRange(maxCount, order.Count - maxCount);
        return new ManagedHistory(database, order, Mailmap.Load(layout, mailmapFile));
    }

    internal static List<string> StartObjects(RefSnapshot refs, IReadOnlyList<string> revisions)
    {
        var starts = new List<string>();
        foreach (var revision in revisions)
        {
            switch (revision)
            {
                case "--branches":
                    AddRefs(refs, "refs/heads/", starts);
                    break;
                case "--remotes":
                    AddRefs(refs, "refs/remotes/", starts);
                    break;
                case "--tags":
                    AddRefs(refs, "refs/tags/", starts);
                    break;
                case "HEAD":
                    starts.Add(refs.Head.Sha ?? throw new ManagedHistoryUnavailableException("HEAD is unborn"));
                    break;
                default:
                    if (IsObjectId(revision))
                    {
                        starts.Add(revision.ToLowerInvariant());
                        break;
                    }
                    var match =
                        refs.Refs.FirstOrDefault(r => r.Name == revision)
                        ?? throw new ManagedHistoryUnavailableException($"ref '{revision}' does not exist");
                    starts.Add(match.Target);
                    break;
            }
        }
        return starts;
    }

    // HEAD, a valid full ref name, a full object id, and the ref-set options LogQuery.AllRefs uses. Short
    // names need git's ref and root-ref resolution rules, so they go to git.
    internal static bool IsSupportedRevision(string revision)
    {
        if (revision is "--branches" or "--remotes" or "--tags" or "HEAD" || IsObjectId(revision))
            return true;
        return revision.StartsWith("refs/", StringComparison.Ordinal) && IsValidRefName(revision);
    }

    // git's check_refname_format: no empty component, no component starting with '.' or ending in ".lock",
    // no "..", "@{", control character, space, ~ ^ : ? * [ \ or DEL, and no '.' at the end.
    internal static bool IsValidRefName(string name)
    {
        if (name.Length == 0 || name == "@" || name.EndsWith('.'))
            return false;
        if (name.Contains("..", StringComparison.Ordinal) || name.Contains("@{", StringComparison.Ordinal))
            return false;
        if (name.Any(c => c < ' ' || c is ' ' or '~' or '^' or ':' or '?' or '*' or '[' or '\\' or '\u007f'))
            return false;
        foreach (var component in name.Split('/'))
        {
            if (component.Length == 0 || component[0] == '.' || component.EndsWith(".lock", StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    private static bool IsFallbackReason(Exception exception) =>
        exception
            is ManagedHistoryUnavailableException
                or InvalidDataException
                or NotSupportedException
                or IOException
                or UnauthorizedAccessException
                or GitCommandException;

    private static bool IsObjectId(string value) => value.Length == ObjectId.HexLength && value.All(char.IsAsciiHexDigit);

    private static void AddRefs(RefSnapshot refs, string prefix, List<string> starts)
    {
        // git lists refs in the byte order of their names and skips a ref whose name is invalid.
        var selected = refs
            .Refs.Where(r => r.Name.StartsWith(prefix, StringComparison.Ordinal) && IsValidRefName(r.Name))
            .Select(r => (Key: Encoding.UTF8.GetBytes(r.Name), r.Target))
            .OrderBy(r => r.Key, ByteOrder);
        foreach (var (_, target) in selected)
            starts.Add(target);
    }

    private static List<HistoryNode> Walk(
        RepositoryLayout layout,
        ObjectDatabase database,
        IReadOnlyList<string> starts,
        CancellationToken cancellationToken
    )
    {
        // git ignores the commit-graph in a shallow repository: the graph would still hold the cut parents.
        var shallow = ShallowFile.Read(layout);
        var graph = shallow is null ? CommitGraph.Load(database.Directories) : null;
        using var session = database.OpenSession();
        return HistoryWalker.Walk(session, graph, shallow, starts, cancellationToken);
    }

    // git log applies mailmap.file and mailmap.blob from every config layer, so ask git for them.
    private static async Task<(string? File, bool HasBlob)> ReadMailmapSettingsAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken
    )
    {
        var result = await runner
            .RunAsync(
                new GitInvocation(
                    layout.CommandDirectory,
                    ["config", "-z", "--type=path", "--get-regexp", @"^mailmap\.(file|blob)$"]
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (result.ExitCode == 1)
            return (null, false);
        if (!result.Success)
            throw new GitCommandException(result);

        string? file = null;
        var hasBlob = false;
        foreach (var record in result.OutputText.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var newline = record.IndexOf('\n');
            var key = newline < 0 ? record : record[..newline];
            var value = newline < 0 ? string.Empty : record[(newline + 1)..];
            if (key == "mailmap.file")
                file = value;
            else if (key == "mailmap.blob" && value.Length > 0)
                hasBlob = true;
        }
        return (file, hasBlob);
    }
}

internal sealed class ManagedHistory(ObjectDatabase database, IReadOnlyList<HistoryNode> order, Mailmap mailmap)
{
    public int Count => order.Count;

    public string ShaAt(int index) => order[index].Sha;

    // Each batch opens and disposes its own read session, so no pack handle is held between batches or
    // while the consumer is idle.
    public async IAsyncEnumerable<CommitInfo> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var position = 0;
        var size = GitHistory.FirstBatchSize;
        while (position < order.Count)
        {
            var start = position;
            var count = Math.Min(size, order.Count - position);
            var batch = await Task.Run(() => ReadBatch(start, count, cancellationToken), cancellationToken).ConfigureAwait(false);
            foreach (var commit in batch)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return commit;
            }
            position += count;
            size = GitHistory.BatchSize;
        }
    }

    private CommitInfo[] ReadBatch(int start, int count, CancellationToken cancellationToken)
    {
        using var session = database.OpenSession();
        var batch = new CommitInfo[count];
        for (var i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = order[start + i];
            var info = node.Info ?? ReadInfo(session, node);
            batch[i] = info with { Author = mailmap.Apply(info.Author), Committer = mailmap.Apply(info.Committer) };
        }
        return batch;
    }

    private static CommitInfo ReadInfo(ObjectReadSession session, HistoryNode node)
    {
        if (!session.TryRead(node.Sha, out var obj) || obj.Type != GitObjectType.Commit)
            throw new InvalidDataException($"Commit {node.Sha} from the commit-graph is not in the object store.");
        var parsed = CommitObjectParser.Parse(node.Sha, obj.Content.Span);
        return new CommitInfo(
            node.Sha,
            node.Parents,
            parsed.Author,
            parsed.Committer,
            CommitObjectParser.ExtractSubject(parsed.Message)
        );
    }
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitHistoryTests`
Expected: PASS, 30 tests (7 + 14 theory rows, 9 facts).

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Log/GitHistory.cs tests/Darkraise.Tests/Git/CrossCheck/CrossCheckHarness.cs tests/Darkraise.Tests/Git/GitHistoryTests.cs
git add src/Darkraise/Git/Log/GitHistory.cs tests/Darkraise.Tests/Git/CrossCheck/CrossCheckHarness.cs tests/Darkraise.Tests/Git/GitHistoryTests.cs
git commit -m "feat(git): read history managed with git fallback"
```

---

### Task 7: Cross-check: topologies, random histories and identities

**Files:**
- Test: `tests/Darkraise.Tests/Git/CrossCheck/RandomHistoryCrossCheckTests.cs`
- Test: `tests/Darkraise.Tests/Git/CrossCheck/TopologyCrossCheckTests.cs`
- Test: `tests/Darkraise.Tests/Git/CrossCheck/IdentityCrossCheckTests.cs`

**Interfaces:**
- Consumes: `CrossCheckHarness`, `GitHistory`, `LogSource`, `ManagedHistoryUnavailableException` (Task 6); `SyntheticHistory` (Task 1); `GitTestEnvironment` (F0)
- Produces: nothing

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

These are the spec's section 7 corpus entries for graph shapes (linear, merges, octopus, criss-cross, orphan roots), mailmap and non-UTF-8 encodings, plus random histories with tied and backwards dates, which is where git's tie-breaking shows. The code they test exists; if one fails, stop and report the first differing record the harness prints rather than adjusting the test, because a difference is a finding against the exit criteria.

- [ ] **Step 1: Write the random-history cross-check**

Create `tests/Darkraise.Tests/Git/CrossCheck/RandomHistoryCrossCheckTests.cs`:

```csharp
namespace Darkraise.Tests.Git.CrossCheck;

public sealed class RandomHistoryCrossCheckTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Theory]
    [InlineData(1, 40)]
    [InlineData(2, 90)]
    [InlineData(3, 300)]
    [InlineData(4, 300)]
    [InlineData(5, 600)]
    [InlineData(6, 90)]
    public async Task Random_histories_match_git_without_and_with_a_commit_graph(int seed, int commits)
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, $"dag{seed}", seed, commits);
        var main = await _environment.GitAsync(repository, "rev-parse", "refs/heads/main");
        string[][] revisionSets =
        [
            ["HEAD"],
            ["refs/heads/main", "HEAD", "--tags"],
            [main, "refs/tags/nested"],
        ];

        Assert.NotEmpty(await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository));
        foreach (var revisions in revisionSets)
            await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, revisions);

        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
        foreach (var revisions in revisionSets)
            await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, revisions);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, maxCount: 7);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Write the topology cross-check**

Create `tests/Darkraise.Tests/Git/CrossCheck/TopologyCrossCheckTests.cs`:

```csharp
namespace Darkraise.Tests.Git.CrossCheck;

public sealed class TopologyCrossCheckTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private Task<string> CommitAsync(string repository, string message) =>
        _environment.CommitFileAsync(repository, "file.txt", message, message);

    [Fact]
    public async Task A_linear_history_matches_git()
    {
        var repository = await _environment.InitRepositoryAsync("linear");
        for (var i = 1; i <= 6; i++)
            await CommitAsync(repository, $"linear {i}");

        Assert.Equal(6, (await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository)).Count);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, ["HEAD"], maxCount: 2);
    }

    [Fact]
    public async Task Merges_tags_remote_refs_and_a_detached_head_match_git()
    {
        var repository = await _environment.InitRepositoryAsync("merges");
        await CommitAsync(repository, "base");
        await _environment.GitAsync(repository, "branch", "feature");
        await CommitAsync(repository, "main work");
        await _environment.GitAsync(repository, "checkout", "-q", "feature");
        await _environment.CommitFileAsync(repository, "feature.txt", "f", "feature work");
        await _environment.GitAsync(repository, "tag", "light");
        await _environment.GitAsync(repository, "tag", "-a", "annotated", "-m", "annotated");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge feature", "feature");
        await _environment.GitAsync(repository, "update-ref", "refs/remotes/origin/main", "HEAD~1");
        await _environment.GitAsync(repository, "symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main");
        await _environment.GitAsync(repository, "checkout", "-q", "--detach", "HEAD~1");
        await CommitAsync(repository, "detached work");

        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, ["refs/tags/annotated", "HEAD"]);
    }

    [Fact]
    public async Task An_octopus_merge_matches_git()
    {
        var repository = await _environment.InitRepositoryAsync("octopus");
        await CommitAsync(repository, "base");
        foreach (var branch in new[] { "b1", "b2", "b3", "b4" })
        {
            await _environment.GitAsync(repository, "checkout", "-q", "-b", branch, "main");
            await _environment.CommitFileAsync(repository, $"{branch}.txt", branch, $"work on {branch}");
        }
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "-m", "octopus", "b1", "b2", "b3", "b4");

        Assert.Equal(4, (await _environment.GitAsync(repository, "log", "-1", "--format=%P")).Split(' ').Length);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
    }

    [Fact]
    public async Task A_criss_cross_merge_matches_git()
    {
        var repository = await _environment.InitRepositoryAsync("criss-cross");
        await CommitAsync(repository, "base");
        await _environment.GitAsync(repository, "branch", "other");
        await CommitAsync(repository, "a1");
        await _environment.GitAsync(repository, "checkout", "-q", "other");
        await _environment.CommitFileAsync(repository, "other.txt", "b1", "b1");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge main into other", "main~0");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge other into main", "other~1");
        await CommitAsync(repository, "a2");
        await _environment.GitAsync(repository, "checkout", "-q", "other");
        await _environment.CommitFileAsync(repository, "other.txt", "b2", "b2");

        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
    }

    [Fact]
    public async Task Orphan_roots_and_unrelated_histories_match_git()
    {
        var repository = await _environment.InitRepositoryAsync("orphans");
        await CommitAsync(repository, "first root");
        await _environment.GitAsync(repository, "checkout", "-q", "--orphan", "second");
        await _environment.CommitFileAsync(repository, "second.txt", "2", "second root");
        await _environment.GitAsync(repository, "checkout", "-q", "--orphan", "third");
        await _environment.CommitFileAsync(repository, "third.txt", "3", "third root");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--allow-unrelated-histories", "-m", "join second", "second");

        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
    }

    [Fact]
    public async Task A_linked_worktree_reads_its_own_head()
    {
        var repository = await _environment.InitRepositoryAsync("main-tree");
        await CommitAsync(repository, "one");
        var worktree = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(repository, "worktree", "add", "-q", "-b", "side", worktree);
        await _environment.CommitFileAsync(worktree, "side.txt", "s", "side work");
        await _environment.GitAsync(worktree, "checkout", "-q", "--detach");
        await _environment.CommitFileAsync(worktree, "side.txt", "d", "detached in the worktree");

        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, worktree);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, worktree, ["HEAD"]);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
    }

    [Fact]
    public async Task Packed_refs_several_packs_and_a_multi_pack_index_match_git()
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "packs", seed: 11, commits: 120);
        await _environment.GitAsync(repository, "repack", "-q", "-d");
        await CommitAsync(repository, "second pack");
        await _environment.GitAsync(repository, "repack", "-q", "-d");
        await CommitAsync(repository, "loose commit");
        await _environment.GitAsync(repository, "pack-refs", "--all");
        await _environment.GitAsync(repository, "multi-pack-index", "write");

        Assert.True(File.Exists(Path.Combine(repository, ".git", "objects", "pack", "multi-pack-index")));
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
    }

    [Fact]
    public async Task Explicit_object_ids_in_either_case_match_git()
    {
        var repository = await _environment.InitRepositoryAsync("ids");
        var first = await CommitAsync(repository, "one");
        await CommitAsync(repository, "two");

        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, [first.ToUpperInvariant()]);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, ["refs/heads/main", first]);
    }

    [Fact]
    public async Task A_ref_with_an_invalid_name_is_ignored_like_git()
    {
        var repository = await _environment.InitRepositoryAsync("bad-ref");
        await CommitAsync(repository, "one");
        var tree = await _environment.GitAsync(repository, "rev-parse", "HEAD^{tree}");
        var hidden = await _environment.GitAsync(repository, "commit-tree", tree, "-m", "only an invalid ref reaches this");
        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "refs", "heads", ".hidden"), hidden + "\n");

        var records = await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);

        Assert.DoesNotContain(records, record => record.StartsWith(hidden, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_empty_repository_yields_nothing_either_way()
    {
        var repository = await _environment.InitRepositoryAsync("empty");

        Assert.Empty(await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 3: Write the identity cross-check**

Create `tests/Darkraise.Tests/Git/CrossCheck/IdentityCrossCheckTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git.CrossCheck;

public sealed class IdentityCrossCheckTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private static void AppendCommit(MemoryStream script, int mark, byte[] author, byte[]? encoding, byte[] message)
    {
        void Write(string text) => script.Write(Encoding.ASCII.GetBytes(text));
        Write($"commit refs/heads/main\nmark :{mark}\nauthor ");
        script.Write(author);
        Write($" 1700000{mark:000} +0100\ncommitter ");
        script.Write(author);
        Write($" 1700001{mark:000} -0230\n");
        if (encoding is not null)
        {
            Write("encoding ");
            script.Write(encoding);
            Write("\n");
        }
        Write($"data {message.Length}\n");
        script.Write(message);
        Write(mark > 1 ? $"\nfrom :{mark - 1}\n\n" : "\n\n");
    }

    [Fact]
    public async Task Mailmap_entries_from_the_work_tree_and_mailmap_file_match_git()
    {
        var repository = await _environment.InitRepositoryAsync("mailmap");
        string[] identities =
        [
            "someone <proper@example.invalid>",
            "x <old@example.invalid>",
            "Y <MIXED@example.INVALID>",
            "Commit Name <shared@example.invalid>",
            "COMMIT NAME <SHARED@example.invalid>",
            "Unknown Name <shared@example.invalid>",
            "other name <shared@example.invalid>",
            "Global <gl@example.invalid>",
            "Untouched <untouched@example.invalid>",
        ];
        using (var script = new MemoryStream())
        {
            for (var i = 0; i < identities.Length; i++)
                AppendCommit(script, i + 1, Encoding.UTF8.GetBytes(identities[i]), null, Encoding.UTF8.GetBytes($"identity {i}"));
            await SyntheticHistory.ImportAsync(_environment, repository, script.ToArray());
        }
        await File.WriteAllTextAsync(
            Path.Combine(repository, ".mailmap"),
            "# comment line\n"
                + "Proper Name <proper@example.invalid>\n"
                + "<fixed@example.invalid> <old@example.invalid>\n"
                + "Both Fixed <both@example.invalid> <Mixed@Example.Invalid>\n"
                + "Named Only <named@example.invalid> Commit Name <shared@example.invalid>\r\n"
                + "Other Named <other@example.invalid> Other Name <shared@example.invalid>\n"
                + "   \n"
        );
        await File.WriteAllTextAsync(
            Path.Combine(_environment.Home, "global.mailmap"),
            "Global Fix <global@example.invalid> <gl@example.invalid>\nProper Override <proper@example.invalid>\n"
        );
        await File.AppendAllTextAsync(Path.Combine(_environment.Home, ".gitconfig"), "[mailmap]\n\tfile = ~/global.mailmap\n");

        var records = string.Join('\n', await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository));

        foreach (
            var mapped in new[]
            {
                "Proper Override",
                "fixed@example.invalid",
                "both@example.invalid",
                "Other Named",
                "global@example.invalid",
                "Unknown Name",
            }
        )
            Assert.Contains(mapped, records);
        Assert.Equal(4, records.Split("Named Only").Length - 1);
    }

    [Fact]
    public async Task A_mailmap_blob_falls_back_to_git()
    {
        var repository = await _environment.InitRepositoryAsync("mailmap-blob");
        await _environment.CommitFileAsync(repository, "names", "Blob Name <test@darkraise.invalid>\n", "add names");
        await _environment.GitAsync(repository, "config", "mailmap.blob", "HEAD:names");
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var query = await CrossCheckHarness.QueryAsync(_environment.Runner, layout, null, null);

        await Assert.ThrowsAsync<ManagedHistoryUnavailableException>(() =>
            CrossCheckHarness.ManagedRecordsAsync(_environment.Runner, layout, query)
        );
        var records = new List<string>();
        await foreach (var commit in GitHistory.ReadAsync(_environment.Runner, layout, query))
            records.Add(CrossCheckHarness.FormatRecord(commit));
        var git = await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query);
        CrossCheckHarness.AssertSameRecords(git, records);
        Assert.Contains("Blob Name", git[0]);
    }

    [Fact]
    public async Task Verified_commit_encodings_match_git()
    {
        var repository = await _environment.InitRepositoryAsync("encodings");
        var latin1 = Encoding.Latin1;
        using (var script = new MemoryStream())
        {
            AppendCommit(
                script,
                1,
                latin1.GetBytes("José <jose@example.invalid>"),
                "ISO-8859-1"u8.ToArray(),
                latin1.GetBytes("Café crème\n\nbody é")
            );
            AppendCommit(
                script,
                2,
                "Euro <e@example.invalid>"u8.ToArray(),
                "ISO-8859-15"u8.ToArray(),
                [.. "price "u8, 0xA4, .. " 5"u8]
            );
            AppendCommit(
                script,
                3,
                CodePages("koi8-r").GetBytes("Иван <ivan@example.invalid>"),
                "KOI8-R"u8.ToArray(),
                CodePages("koi8-r").GetBytes("Привет")
            );
            AppendCommit(script, 4, latin1.GetBytes("Latin é <l@example.invalid>"), null, latin1.GetBytes("no header é"));
            AppendCommit(
                script,
                5,
                "Bad <b@example.invalid>"u8.ToArray(),
                "UTF-8"u8.ToArray(),
                [.. "bad "u8, 0xFF, .. " byte"u8]
            );
            AppendCommit(
                script,
                6,
                "Win <w@example.invalid>"u8.ToArray(),
                "windows-1252"u8.ToArray(),
                [.. "euro "u8, 0x80, .. " sign"u8]
            );
            AppendCommit(
                script,
                7,
                "Win <w@example.invalid>"u8.ToArray(),
                "windows-1252"u8.ToArray(),
                [.. "undefined "u8, 0x81, .. " byte"u8]
            );
            await SyntheticHistory.ImportAsync(_environment, repository, script.ToArray());
        }

        var records = string.Join('\n', await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository));

        foreach (
            var text in new[]
            {
                "José",
                "Café crème",
                "price € 5",
                "Иван",
                "Привет",
                "euro € sign",
                "undefined \uFFFD byte",
                "no header \uFFFD",
            }
        )
            Assert.Contains(text, records);
    }

    [Fact]
    public async Task Unverified_commit_encodings_are_read_through_git()
    {
        var repository = await _environment.InitRepositoryAsync("unverified");
        var shiftJis = CodePages("shift_jis");
        using (var script = new MemoryStream())
        {
            AppendCommit(script, 1, "Plain <p@example.invalid>"u8.ToArray(), null, "plain"u8.ToArray());
            AppendCommit(
                script,
                2,
                shiftJis.GetBytes("日本 <nihon@example.invalid>"),
                "Shift_JIS"u8.ToArray(),
                shiftJis.GetBytes("日本語のメッセージ")
            );
            AppendCommit(script, 3, "Greek <g@example.invalid>"u8.ToArray(), "ISO-8859-7"u8.ToArray(), [.. "alpha "u8, 0xE1]);
            AppendCommit(
                script,
                4,
                "Unknown <u@example.invalid>"u8.ToArray(),
                "x-darkraise-unknown"u8.ToArray(),
                Encoding.UTF8.GetBytes("raw é")
            );
            await SyntheticHistory.ImportAsync(_environment, repository, script.ToArray());
        }
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var query = await CrossCheckHarness.QueryAsync(_environment.Runner, layout, null, null);

        // Without a commit-graph the walk meets the commits; with one, the first batch does.
        foreach (var withGraph in new[] { false, true })
        {
            if (withGraph)
                await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                CrossCheckHarness.ManagedRecordsAsync(_environment.Runner, layout, query)
            );
            var records = new List<string>();
            await foreach (var commit in GitHistory.ReadAsync(_environment.Runner, layout, query))
                records.Add(CrossCheckHarness.FormatRecord(commit));
            var git = await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query);
            CrossCheckHarness.AssertSameRecords(git, records);
            Assert.Contains("日本語のメッセージ", string.Join('\n', git));
        }
    }

    [Fact]
    public async Task A_mailmap_git_reads_differently_sends_the_read_to_git()
    {
        var repository = await _environment.InitRepositoryAsync("odd-mailmap");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "one");
        await File.WriteAllBytesAsync(
            Path.Combine(repository, ".mailmap"),
            [.. "Na"u8, 0xFF, .. "me <test@darkraise.invalid>\n"u8]
        );
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var query = await CrossCheckHarness.QueryAsync(_environment.Runner, layout, null, null);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            CrossCheckHarness.ManagedRecordsAsync(_environment.Runner, layout, query)
        );
        var records = new List<string>();
        await foreach (var commit in GitHistory.ReadAsync(_environment.Runner, layout, query))
            records.Add(CrossCheckHarness.FormatRecord(commit));
        CrossCheckHarness.AssertSameRecords(await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query), records);
    }

    private static Encoding CodePages(string name)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(name);
    }

    public void Dispose() => _environment.Dispose();
}
```

The mailmap case writes `mailmap.file` into the isolated global config (`<Home>/.gitconfig`), which only `git config` can see, and the content assertions prove each feature was exercised, not merely equal.

- [ ] **Step 4: Run the cross-checks**

Run: `tools/test.sh Darkraise.Tests.Git.CrossCheck`
Expected: PASS, 21 tests (6 theory rows, 15 facts).

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Git/CrossCheck/RandomHistoryCrossCheckTests.cs tests/Darkraise.Tests/Git/CrossCheck/TopologyCrossCheckTests.cs tests/Darkraise.Tests/Git/CrossCheck/IdentityCrossCheckTests.cs
git add tests/Darkraise.Tests/Git/CrossCheck/RandomHistoryCrossCheckTests.cs tests/Darkraise.Tests/Git/CrossCheck/TopologyCrossCheckTests.cs tests/Darkraise.Tests/Git/CrossCheck/IdentityCrossCheckTests.cs
git commit -m "test(git): cross-check topologies and identities"
```

---

### Task 8: Cross-check: storage formats, scale and real repositories

**Files:**
- Test: `tests/Darkraise.Tests/Git/CrossCheck/StorageCrossCheckTests.cs`
- Test: `tests/Darkraise.Tests/Git/CrossCheck/LargeHistoryCrossCheckTests.cs`
- Test: `tests/Darkraise.Tests/Git/CrossCheck/RealRepositoryCrossCheckTests.cs`

**Interfaces:**
- Consumes: `CrossCheckHarness`, `GitHistory`, `LogSource`, `ManagedHistoryUnavailableException` (Task 6); `CommitGraph` (Task 3); `ObjectDatabase` (F1); `SyntheticHistory` (Task 1); `GitTestEnvironment` (F0)
- Produces: `CrossCheckRepositoriesFactAttribute` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-low
**Executor:** codex gpt-6-sol / low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

The remaining spec section 7 corpus: shallow clones, alternates, replace refs (which must go to git), split commit-graph chains, stale commit-graphs, and the 50,000-commit repository; then the opt-in run over real repositories. As in Task 7, a failure is a finding: stop and report the first differing record.

- [ ] **Step 1: Write the storage cross-check**

Create `tests/Darkraise.Tests/Git/CrossCheck/StorageCrossCheckTests.cs`:

```csharp
using Darkraise.Git.Log;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git.CrossCheck;

public sealed class StorageCrossCheckTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<string> CreateSourceAsync(string name)
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, name, seed: 21, commits: 80);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        return repository;
    }

    [Fact]
    public async Task A_shallow_clone_cuts_parents_like_git()
    {
        var source = await CreateSourceAsync("source");
        var clone = Path.Combine(_environment.Root, "shallow");
        await _environment.GitAsync(
            _environment.Root,
            "clone",
            "-q",
            "--depth",
            "3",
            "--no-single-branch",
            new Uri(source).AbsoluteUri,
            clone
        );
        Assert.True(File.Exists(Path.Combine(clone, ".git", "shallow")));

        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, clone);
        await _environment.GitAsync(clone, "commit-graph", "write", "--reachable");
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, clone);
    }

    [Fact]
    public async Task A_repository_made_shallow_ignores_its_full_commit_graph()
    {
        // The graph still records the parents the shallow file cuts; git ignores the graph, so must the reader.
        var repository = await CreateSourceAsync("made-shallow");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var boundary = await _environment.GitAsync(repository, "rev-parse", "main~2");
        var full = int.Parse(await _environment.GitAsync(repository, "rev-list", "--count", "main"));
        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "shallow"), boundary + "\n");

        var records = await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, ["refs/heads/main"]);

        Assert.InRange(records.Count, 3, full - 1);
    }

    [Fact]
    public async Task Alternates_and_a_graph_in_the_alternate_match_git()
    {
        var source = await CreateSourceAsync("source");
        await _environment.GitAsync(source, "commit-graph", "write", "--reachable");
        var clone = Path.Combine(_environment.Root, "shared");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--shared", source, clone);
        await _environment.CommitFileAsync(clone, "new.txt", "n", "commit only the clone has");

        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, clone);
    }

    [Fact]
    public async Task Replace_refs_fall_back_to_git()
    {
        var repository = await _environment.InitRepositoryAsync("replaced");
        var one = await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        await _environment.CommitFileAsync(repository, "a.txt", "2", "two");
        var three = await _environment.CommitFileAsync(repository, "a.txt", "3", "three");
        await _environment.GitAsync(repository, "replace", one, three);
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var query = await CrossCheckHarness.QueryAsync(_environment.Runner, layout, null, null);

        Assert.Equal(LogSource.Git, GitHistory.Resolve(layout, query, LogSource.Managed));
        await Assert.ThrowsAsync<ManagedHistoryUnavailableException>(() =>
            CrossCheckHarness.ManagedRecordsAsync(_environment.Runner, layout, query)
        );
        var records = new List<string>();
        await foreach (var commit in GitHistory.ReadAsync(_environment.Runner, layout, query))
            records.Add(CrossCheckHarness.FormatRecord(commit));
        CrossCheckHarness.AssertSameRecords(await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query), records);
    }

    [Fact]
    public async Task A_split_commit_graph_chain_matches_git()
    {
        var repository = await CreateSourceAsync("split");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");
        foreach (var round in new[] { "b", "c" })
        {
            await _environment.GitAsync(repository, "checkout", "-q", "-b", $"{round}-one", "main");
            await _environment.CommitFileAsync(repository, $"{round}1.txt", round, $"{round} side 1");
            await _environment.GitAsync(repository, "checkout", "-q", "-b", $"{round}-two", "main");
            await _environment.CommitFileAsync(repository, $"{round}2.txt", round, $"{round} side 2");
            await _environment.GitAsync(repository, "checkout", "-q", "main");
            await _environment.CommitFileAsync(repository, $"{round}.txt", round, $"{round} main");
            await _environment.GitAsync(repository, "merge", "-q", "-m", $"octopus {round}", $"{round}-one", $"{round}-two");
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");
        }
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);

        Assert.Equal(3, CommitGraph.Load(ObjectDatabase.Open(layout).Directories)!.LayerCount);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
    }

    [Fact]
    public async Task Commits_newer_than_a_stale_commit_graph_match_git()
    {
        var repository = await CreateSourceAsync("stale");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "after-graph", "main~2");
        await _environment.CommitFileAsync(repository, "late.txt", "1", "after the graph 1");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge after the graph", "after-graph");
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);

        Assert.False(CommitGraph.Load(ObjectDatabase.Open(layout).Directories)!.TryFind(Convert.FromHexString(head), out _));
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
    }

    public void Dispose() => _environment.Dispose();
}
```

`A_repository_made_shallow_ignores_its_full_commit_graph` is the case that fails if the reader trusted a commit-graph in a shallow repository: the graph still records the parents the shallow file cuts.

- [ ] **Step 2: Write the 50,000-commit cross-check**

Create `tests/Darkraise.Tests/Git/CrossCheck/LargeHistoryCrossCheckTests.cs`:

```csharp
namespace Darkraise.Tests.Git.CrossCheck;

public sealed class LargeHistoryCrossCheckTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public async Task Fifty_thousand_commits_match_git_without_and_with_a_commit_graph()
    {
        var repository = await _environment.InitRepositoryAsync("big");
        await SyntheticHistory.ImportAsync(_environment, repository, SyntheticHistory.MainLineScript(50_000));

        Assert.Equal(50_000, (await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository)).Count);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        Assert.Equal(50_000, (await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository)).Count);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 3: Write the opt-in real-repository cross-check**

Create `tests/Darkraise.Tests/Git/CrossCheck/RealRepositoryCrossCheckTests.cs`:

```csharp
using System.Diagnostics;
using Darkraise.Git.Log;
using Xunit.Abstractions;

namespace Darkraise.Tests.Git.CrossCheck;

// Real repositories are the owner's own, so this runs only when they are named explicitly.
public sealed class CrossCheckRepositoriesFactAttribute : FactAttribute
{
    public const string Variable = "DARKRAISE_GIT_CROSSCHECK_REPOS";

    public CrossCheckRepositoriesFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            Skip = $"Set {Variable} to ';'-separated repository paths to cross-check them.";
    }
}

public sealed class RealRepositoryCrossCheckTests(ITestOutputHelper output) : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [CrossCheckRepositoriesFact]
    public async Task Listed_repositories_match_git()
    {
        var paths = Environment
            .GetEnvironmentVariable(CrossCheckRepositoriesFactAttribute.Variable)!
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // The isolated config does not carry the owner's safe.directory entries, and these repositories are
        // owned by another SID than the test process when they live on a shared drive.
        await File.AppendAllTextAsync(Path.Combine(_environment.Home, ".gitconfig"), "[safe]\n\tdirectory = *\n");

        Assert.NotEmpty(paths);

        foreach (var path in paths)
        {
            var layout = await CrossCheckHarness.LayoutAsync(_environment, path);
            var query = await CrossCheckHarness.QueryAsync(_environment.Runner, layout, null, null);
            var reason = GitHistory.UnsupportedReason(layout, query);
            Assert.True(reason is null, $"{path}: the managed reader was not chosen: {reason}");

            var stopwatch = Stopwatch.StartNew();
            var git = await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query);
            var gitTime = stopwatch.Elapsed;
            stopwatch.Restart();
            var managed = await CrossCheckHarness.ManagedRecordsAsync(_environment.Runner, layout, query);
            var managedTime = stopwatch.Elapsed;

            output.WriteLine(
                $"{path}: {git.Count} commits; git {gitTime.TotalMilliseconds:F0} ms, managed {managedTime.TotalMilliseconds:F0} ms"
            );
            CrossCheckHarness.AssertSameRecords(git, managed);
        }
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 4: Run the cross-checks**

Run: `tools/test.sh Darkraise.Tests.Git.CrossCheck`
Expected: 28 passed, 1 skipped (Task 7's 21, then 6 storage facts and the 50,000-commit fact; the real-repository fact skips without `DARKRAISE_GIT_CROSSCHECK_REPOS`).

- [ ] **Step 5: Run the real-repository cross-check on the spec's corpus**

Run it as one Bash call. The log keeps the full output, `exit` shows the test run's own status, and the build server is shut down whatever happens:

```bash
W=.superpowers/sdd/2026-10-05-darkraise-git-history-v0.1b
START=$(date +%s)
DARKRAISE_GIT_CROSSCHECK_REPOS='D:\Repositories\Personal\darkraise-framework;D:\Repositories\Community\sourcegit;D:\Repositories\Personal\sourced' \
  timeout 900 dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --nologo --filter "FullyQualifiedName~RealRepositoryCrossCheckTests" \
  --logger "console;verbosity=detailed" > $W/real-repositories.log 2>&1
echo "exit $?"
source tools/lib.sh && kill_spawned_since testhost "$START"
dotnet build-server shutdown
grep -E "commits;|Passed |Failed |Error Message" -A3 $W/real-repositories.log
```

Expected: `exit 0`, one `commits;` line per repository with git and managed timings, and `Passed`. A repository missing on this machine is a setup problem: report it and run the other two. A non-zero exit (the test asserts the managed reader is chosen for every repository and equals git) is a finding: stop and report the first differing record or the reason the log shows. `exit 124` means the timeout fired: report it.

- [ ] **Step 6: Commit**

```bash
csharpier format tests/Darkraise.Tests/Git/CrossCheck/StorageCrossCheckTests.cs tests/Darkraise.Tests/Git/CrossCheck/LargeHistoryCrossCheckTests.cs tests/Darkraise.Tests/Git/CrossCheck/RealRepositoryCrossCheckTests.cs
git add tests/Darkraise.Tests/Git/CrossCheck/StorageCrossCheckTests.cs tests/Darkraise.Tests/Git/CrossCheck/LargeHistoryCrossCheckTests.cs tests/Darkraise.Tests/Git/CrossCheck/RealRepositoryCrossCheckTests.cs
git commit -m "test(git): cross-check storage formats and scale"
```

---

### Task 9: Managed graph benchmark

**Files:**
- Test: `tests/Darkraise.Tests/Git/ManagedGraphBenchmarkTests.cs`
- Modify: `docs/superpowers/plans/2026-10-05-darkraise-git-history-v0.1b.md` (append a `## Measurements` section)

**Interfaces:**
- Consumes: `BenchmarkFactAttribute`, `LaneLayoutBuilder`, `RefStore`, `LogQuery` (F0); `GitHistory`, `LogSource`, `CrossCheckHarness` (Task 6); `SyntheticHistory` (Task 1)
- Produces: nothing

**Implementer:** dr-superpowers:impl-sonnet-low
**Executor:** codex gpt-6-sol / low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

This measures the spec's v0.1b bars on the managed path: the first graph screen in under 500 ms and the full graph in under 2 s for 50,000 commits. The first screen is the app's first 500-row batch (contracts 4.2). It sits beside F0's `GraphBenchmarkTests` and uses its `BenchmarkFact` gate.

- [ ] **Step 1: Write the benchmark test**

Create `tests/Darkraise.Tests/Git/ManagedGraphBenchmarkTests.cs`:

```csharp
using System.Diagnostics;
using Darkraise.Git.Graph;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;
using Darkraise.Tests.Git.CrossCheck;
using Xunit.Abstractions;

namespace Darkraise.Tests.Git;

// The spec's v0.1b bars on the managed path: first screen (the app's first 500-row batch) under 500 ms and
// the full graph under 2 s for 50,000 commits, timed from reading refs to the last lane row.
public sealed class ManagedGraphBenchmarkTests(ITestOutputHelper output) : IDisposable
{
    private const int CommitCount = 50_000;
    private const int ScreenRows = 500;

    private readonly GitTestEnvironment _environment = new();

    private async Task<(TimeSpan FirstScreen, TimeSpan Full, int Count)> MeasureAsync(RepositoryLayout layout, LogSource source)
    {
        var stopwatch = Stopwatch.StartNew();
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        var builder = new LaneLayoutBuilder();
        TimeSpan? firstScreen = null;
        var count = 0;
        // ReadManagedAsync cannot fall back to git, so a managed timing is always the managed reader's.
        var commits =
            source == LogSource.Managed
                ? GitHistory.ReadManagedAsync(_environment.Runner, layout, LogQuery.AllRefs(refs))
                : GitHistory.ReadAsync(_environment.Runner, layout, LogQuery.AllRefs(refs), LogSource.Git);
        await foreach (var commit in commits)
        {
            builder.Add(commit.Sha, commit.Parents);
            if (++count == ScreenRows)
                firstScreen = stopwatch.Elapsed;
        }
        return (firstScreen ?? stopwatch.Elapsed, stopwatch.Elapsed, count);
    }

    private void Report(string label, (TimeSpan FirstScreen, TimeSpan Full, int Count) timing) =>
        output.WriteLine(
            $"{label}: first screen {timing.FirstScreen.TotalMilliseconds:F0} ms, full graph {timing.Full.TotalMilliseconds:F0} ms"
        );

    [BenchmarkFact]
    public async Task Fifty_thousand_commits_meet_the_managed_reader_bars()
    {
        var repository = await _environment.InitRepositoryAsync("big");
        await SyntheticHistory.ImportAsync(_environment, repository, SyntheticHistory.MainLineScript(CommitCount));
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);

        // Warm up once so the timings reflect steady state; the AOT-compiled app has no JIT on first open.
        await MeasureAsync(layout, LogSource.Managed);
        var withoutGraph = await MeasureAsync(layout, LogSource.Managed);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var withGraph = await MeasureAsync(layout, LogSource.Managed);
        var gitWithGraph = await MeasureAsync(layout, LogSource.Git);

        Report("managed, no commit-graph", withoutGraph);
        Report("managed, commit-graph   ", withGraph);
        Report("git log, commit-graph   ", gitWithGraph);
        Assert.Equal(CommitCount, withoutGraph.Count);
        Assert.Equal(CommitCount, withGraph.Count);
        Assert.True(withGraph.FirstScreen < TimeSpan.FromMilliseconds(500), $"first screen took {withGraph.FirstScreen}");
        Assert.True(withGraph.Full < TimeSpan.FromSeconds(2), $"full graph took {withGraph.Full}");
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Confirm it is skipped by default**

Run: `tools/test.sh Darkraise.Tests.Git.ManagedGraphBenchmarkTests`
Expected: 0 failed, 1 skipped.

- [ ] **Step 3: Run the benchmark and record the timings**

Run it as one Bash call, so the build server is shut down whatever happens:

```bash
W=.superpowers/sdd/2026-10-05-darkraise-git-history-v0.1b
START=$(date +%s)
DARKRAISE_GIT_BENCH=1 timeout 900 dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --nologo \
  --filter "FullyQualifiedName~ManagedGraphBenchmarkTests" --logger "console;verbosity=detailed" > $W/benchmark.log 2>&1
echo "exit $?"
source tools/lib.sh && kill_spawned_since testhost "$START"
dotnet build-server shutdown
grep -E "first screen|Passed |Failed |Error Message" -A3 $W/benchmark.log
```

Expected: `exit 0`, three timing lines and `Passed`. A non-zero exit with an `Error Message` from either bar's assertion is a finding against the spec's quality bar, not something to tune away in this task: stop and report the three timing lines. `exit 124` means the timeout fired: report it.

Append the three printed lines, with today's date and the build configuration (Debug, the `dotnet test` default), under a `## Measurements` heading at the end of this plan file.

- [ ] **Step 4: Commit**

```bash
csharpier format tests/Darkraise.Tests/Git/ManagedGraphBenchmarkTests.cs
git add tests/Darkraise.Tests/Git/ManagedGraphBenchmarkTests.cs
git add -f docs/superpowers/plans/2026-10-05-darkraise-git-history-v0.1b.md
git commit -m "test(git): benchmark the managed history reader"
```

---

### Task 10: Documentation and final verification

**Files:**
- Modify: `CLAUDE.md` (the `### Git Utilities` section as plans F0 Task 14 and F1 Task 12 left it)

**Interfaces:**
- Consumes: the public API of Task 6 (Contracts) for the example; the baseline log from Task 1
- Produces: nothing

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: Confirm F0's and F1's documentation text is present**

Run (Grep tool, or from Git Bash):

```bash
grep -n 'await foreach (var commit in GitLog.ReadAsync(runner, open.Layout, LogQuery.AllRefs(refs)))' CLAUDE.md
grep -n 'Namespaces: `Darkraise.Git.Execution`, `.Layout`, `.Refs`, `.Log`, `.Graph`, `.Objects`. Reads set `GIT_OPTIONAL_LOCKS=0`;' CLAUDE.md
```

Expected: each prints one line. If either prints nothing, stop and report: the text this task edits differs from what F0's Task 14 and F1's Task 12 wrote.

- [ ] **Step 2: Document the managed history reader**

In `CLAUDE.md`, replace this line (written by F0's Task 14):

```csharp
await foreach (var commit in GitLog.ReadAsync(runner, open.Layout, LogQuery.AllRefs(refs)))
```

with:

```csharp
await foreach (var commit in GitHistory.ReadAsync(runner, open.Layout, LogQuery.AllRefs(refs)))
```

Then insert these lines directly before the line beginning `Namespaces: \`Darkraise.Git.Execution\`` (written by F1's Task 12), followed by one blank line:

```markdown
`GitHistory.ReadAsync` reads history without git (refs, commit-graph, multi-pack-index, objects) and yields exactly
what `git log --topo-order` would; it falls back to `GitLog` by itself when `GitHistory.Resolve` says `Git` or the
walk cannot finish, and `LogSource.Git` forces git. `tests/Darkraise.Tests/Git/CrossCheck/` holds the harness that
enforces the equality; set `DARKRAISE_GIT_CROSSCHECK_REPOS` to `;`-separated repository paths to check real ones.
```

- [ ] **Step 3: Confirm no IL or AOT warnings were introduced**

Run: `tools/build.sh --warnings src/Darkraise/Darkraise.csproj`
Expected: build succeeds; no listed warning mentions a file under `src/Darkraise/Git/`.

- [ ] **Step 4: Run the Git tests**

Run: `tools/test.sh Darkraise.Tests.Git`
Expected: 0 failed. This plan adds 123 tests (35 + 9 + 7 + 7 + 7 + 30 + 21 + 7) and 2 skipped (the real-repository run and the benchmark); with F0's 93 passed and 1 skipped and F1's 115 that is 331 passed and 3 skipped. If F0's or F1's count on `master` differs, the total is theirs plus 123.

- [ ] **Step 5: Run the full suite and compare with the baseline**

First run the suite as a background task and wait for its completion notification before going on:

```bash
tools/test.sh > .superpowers/sdd/2026-10-05-darkraise-git-history-v0.1b/final-test.log 2>&1
```

Then confirm the run completed, and only then compare failures with the baseline:

```bash
W=.superpowers/sdd/2026-10-05-darkraise-git-history-v0.1b
sed -n '/^--- build errors/,/^--- failed tests/p' $W/final-test.log
grep -E "^(  Total tests|Passed!|Failed!|Test summary|TIMED OUT|exit [0-9]+)" $W/final-test.log
grep -E "^\s*Failed " $W/baseline-test.log | sed -E 's/ \[[^]]*\]$//' | sort -u > $W/baseline-failed.txt
grep -E "^\s*Failed " $W/final-test.log | sed -E 's/ \[[^]]*\]$//' | sort -u > $W/final-failed.txt
wc -l < $W/final-failed.txt
comm -13 $W/baseline-failed.txt $W/final-failed.txt
```

Expected: the build-errors block holds only its two heading lines; the summary grep shows a `Passed!` or `Failed!` totals line, an `exit` line, and no `TIMED OUT`. A missing totals line, a `TIMED OUT`, or a build error means the run did not complete: stop and report it, because an empty comparison then proves nothing. `tools/test.sh` lists at most 100 failed tests, so if `wc -l` prints 100 or more, stop and report. Otherwise the `comm` output (failures that are new since Task 1's baseline) must be empty. A failure in both logs is pre-existing: list it in your report, do not fix it here. Any new failure is a defect in this branch: stop and report it.

- [ ] **Step 6: Commit**

```bash
git add CLAUDE.md
git commit -m "docs(git): document managed history"
```
