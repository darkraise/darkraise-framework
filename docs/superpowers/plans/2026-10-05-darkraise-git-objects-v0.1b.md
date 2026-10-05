# Darkraise.Git Objects v0.1b Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add `Darkraise.Git.Objects`: a managed, read-only SHA-1 object reader (loose objects, pack index v2, packfiles with offset and reference deltas, alternates) and the file-only check that tells callers when to fall back to the git CLI.

**Architecture:** `ObjectStoreSupport.Check` reads config and files to decide whether a repository is safe for managed reads. `ObjectDatabase.Open` resolves the objects directory and its alternates once; `OpenSession` returns an `ObjectReadSession` that opens pack handles (shared for read, write and delete) on first use, looks objects up in every pack index, then in loose files, then rescans for packs a repack created, resolves delta chains iteratively through a bounded delta-base cache, and releases every handle on `Dispose`. Everything lives in core `Darkraise` under `src/Darkraise/Git/Objects/`, BCL only.

**Tech Stack:** .NET 10 (`net10.0`), C# latest, `System.IO.Compression.ZLibStream`, `RandomAccess`, `BinaryPrimitives`, xUnit 2.9 (`tests/Darkraise.Tests`), Git for Windows 2.53.0 for fixtures and as the test oracle.

**Spec:** `../sourced/docs/superpowers/specs/2026-10-05-sourced-product-design.md`

**Execution:** subagent — `claude --model sonnet --effort high` — darkraise-framework's CLAUDE.md standing rule: "Plans are executed subagent-driven"; one task is heavy (Task 10) and nine carry Codex executor lines.

**Program:** `../sourced/docs/superpowers/specs/2026-10-05-sourced-product-design.md` — sub-project 1 of 3 — next: Sourced app

**Plan review:** 2026-10-05 — dr-superpowers:judge-opus — executability 18 / coherence 18 / coverage 18 / assumptions 17 (round 2)

> **External executors:** codex

## Global Constraints

- Work happens in `D:\Repositories\Personal\darkraise-framework` on branch `feat/git-objects-v0.1b`, created in place from `master` after plan F0's branch (`feat/git-engine-v0.1a`) has been merged (no worktree: `darkraise-modder` and Sourced reference this repo by relative project path).
- Core `Darkraise` targets `net10.0`, uses only the .NET BCL, and has `IsAotCompatible=true`: no new `PackageReference` in `src/Darkraise`, no reflection, no `dynamic`; regular expressions use `[GeneratedRegex]`.
- New engine code lives under `src/Darkraise/Git/Objects/` with namespace `Darkraise.Git.Objects`. This plan adds no other engine folder.
- File-scoped namespaces, nullable enabled, `ArgumentNullException.ThrowIfNull` on public entry points, `CancellationToken cancellationToken = default` as the last parameter, `Async` suffix, `ConfigureAwait(false)` on every await in library code.
- No XML doc comments are required (CS1591 is suppressed). Add a code comment only when the reason is non-obvious.
- Git minimum version at runtime: 2.40. The test suite needs git 2.45+ (`GitTestEnvironment` checks this); `An_incremental_multi_pack_index_chain_is_reported` needs 2.47+ for `multi-pack-index write --incremental`. The development machine has 2.53.0.
- Tests: `tests/Darkraise.Tests/Git/`, namespace `Darkraise.Tests.Git`, xUnit 2.9 (`[Fact]`, `[Theory]`). Git tests run real git through `GitTestEnvironment`'s isolated runner and never read the owner's global or system git config.
- Run tests with `tools/test.sh <filter>` (the filter becomes `FullyQualifiedName~<filter>`). Build with `tools/build.sh --warnings <project>`.
- Format every changed `.cs` file with `csharpier format <files>` before committing (the standalone CLI, not `dotnet csharpier`).
- Commits: `<type>(<scope>): <subject>`, imperative, ≤50 characters, local only. Never push.
- File-handle policy (spec 6.1): every file under an objects directory is opened with `FileShare.ReadWrite | FileShare.Delete`; pack-file handles exist only inside an `ObjectReadSession` and are closed by its `Dispose`; index and loose files are read whole and closed at once.
- `Darkraise.Git.Objects` is read-only: it never writes under the repository and never starts a git process.

## Contracts

All paths are relative to the darkraise-framework root. Program-contract names (`docs/superpowers/specs/2026-10-05-sourced-program-contracts.md` in the Sourced repository, section 3 "F1") are reproduced exactly.

**Consumed from plan F0** (copied from F0's Contracts; all exist on `master` before Task 1)
- `src/Darkraise/Git/Execution/GitInvocation.cs`: `public sealed record GitInvocation(string WorkingDirectory, IReadOnlyList<string> Arguments) { bool IsRead = true; ReadOnlyMemory<byte>? StandardInput; IProgress<GitProgress>? Progress; }` (init-only); `public sealed record GitRunResult(IReadOnlyList<string> Arguments, int ExitCode, byte[] StandardOutput, string StandardError, TimeSpan Duration) { bool Success; string OutputText; }`
- `src/Darkraise/Git/Execution/GitRunner.cs`: `public sealed class GitRunner { Task<GitRunResult> RunAsync(GitInvocation invocation, CancellationToken cancellationToken = default); }` — cancellation kills git's whole process tree
- `tests/Darkraise.Tests/Git/GitTestEnvironment.cs`: `internal sealed class GitTestEnvironment : IDisposable { string Root; string Home; GitRunner Runner; string CreateDirectory(string relativePath); Task<string> GitAsync(string workingDirectory, params string[] arguments); Task<string> InitRepositoryAsync(string name, params string[] initArguments); Task<string> CommitFileAsync(string repository, string relativePath, string content, string message, params string[] commitArguments); void Dispose(); }` — `GitAsync` runs as a write (`IsRead = false`, so `-c gc.auto=0`), throws `InvalidOperationException` with stderr on a non-zero exit, and returns stdout without trailing newlines; `CommitFileAsync` returns the new HEAD SHA; `InitRepositoryAsync` creates `<Root>/<name>` with branch `main`; the isolated runner also sets `protocol.file.allow=always` and `core.autocrlf=false`
- `src/Darkraise/Git/Layout/RepositoryLayout.cs`: `public enum ObjectFormat { Sha1, Sha256 }`; `public enum RefStorage { Files, Reftable }`; `public sealed record RepositoryLayout(string? WorkTree, string GitDir, string CommonDir, bool IsBare, bool IsLinkedWorktree, bool IsSubmodule, ObjectFormat ObjectFormat, RefStorage RefStorage)` (absolute Windows paths without a trailing separator); `public sealed record RepositoryOpenResult(RepositoryLayout? Layout, RepositoryOpenError Error, string? Message) { bool Success; }` with `[MemberNotNullWhen(true, nameof(Layout))]` on `Success`
- `src/Darkraise/Git/Layout/RepositoryLocator.cs`: `public static class RepositoryLocator { static Task<RepositoryOpenResult> OpenAsync(GitRunner runner, string path, CancellationToken cancellationToken = default); }`

**`src/Darkraise/Git/Objects/ObjectDirectories.cs`** (Task 1)
- `internal static class ObjectDirectories { const int MaxAlternateDepth = 5; static IReadOnlyList<string> Resolve(string objectsDirectory); static bool TryUnquote(string quoted, out string value); static string Normalize(string path); static string? ReadShared(string path); }`
- `Resolve` returns the normalized `objectsDirectory` first, then every alternate depth-first in file order: `#` lines and blank lines skipped, `"`-quoted lines C-unquoted, relative paths resolved against the directory holding that `info/alternates`, missing directories skipped, duplicates (case-insensitive) skipped, and an alternates file read only while its depth is at most 5 (git's limit). `Normalize` is `Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))`. `ReadShared` returns null for a missing file or directory.

**`src/Darkraise/Git/Objects/ObjectStoreSupport.cs`** (Task 2)
- `public enum ObjectStoreUnsupportedReason { None, Sha256, PartialClone, ReplaceRefs, Grafts, IncrementalMultiPackIndex, Reftable }`
- `public static class ObjectStoreSupport { static ObjectStoreUnsupportedReason Check(RepositoryLayout layout); internal static bool ConfigDeclaresPromisor(string? config); internal static List<ConfigEntry> ParseConfig(string text); internal static bool IsTrue(string? value); internal readonly record struct ConfigEntry(string Section, string? Subsection, string Key, string? Value); }` — files only, no git process. First match wins, in this order: `Sha256` (layout object format); `PartialClone` (any `remote.<name>.promisor` value that is true, any non-empty `remote.<name>.partialclonefilter`, or a non-empty `extensions.partialClone`, found in `<common dir>/config`, `<git dir>/config.worktree`, or any file they include through `include.path` / `includeIf.<condition>.path` (conditions not evaluated, depth at most 10); or a `*.promisor` file in any resolved `objects/pack`); `Reftable` (layout ref storage); `ReplaceRefs` (a file under `<common dir>/refs/replace/` or a ` refs/replace/` line in `packed-refs`); `Grafts` (`<common dir>/info/grafts` exists); `IncrementalMultiPackIndex` (`objects/pack/multi-pack-index.d/multi-pack-index-chain` in any resolved objects directory); else `None`. `ParseConfig` lower-cases section and key names, keeps subsections as written (old-style `[a.b]` subsections lower-cased), and returns a null value for a key without `=`. `IsTrue` follows git's boolean rules (no `=` true, empty false, true/yes/on and false/no/off in any case, otherwise an integer with an optional k/m/g suffix that is true unless zero; anything unparseable counts as true).

**`src/Darkraise/Git/Objects/DeltaApplier.cs`** (Task 3)
- `internal static class DeltaApplier { static byte[] Apply(ReadOnlySpan<byte> baseObject, ReadOnlySpan<byte> delta); static ulong ReadSize(ReadOnlySpan<byte> delta, ref int position); }` — throws `InvalidDataException` for any malformed delta

**`src/Darkraise/Git/Objects/GitObject.cs`** (Task 4)
- `public enum GitObjectType { Commit = 1, Tree = 2, Blob = 3, Tag = 4 }`
- `public sealed record GitObject(GitObjectType Type, ReadOnlyMemory<byte> Content)`
- `internal static class ObjectId { const int Length = 20; const int HexLength = 40; static byte[] Parse(string sha); static string ToHex(ReadOnlySpan<byte> id); static void Verify(ReadOnlySpan<byte> id, GitObjectType type, ReadOnlySpan<byte> content); static string TypeName(GitObjectType type); }` — `Parse` accepts either hex case, throws `ArgumentNullException` for null and `ArgumentException` otherwise; `ToHex` returns lower case; `Verify` throws `InvalidDataException` unless `id` is the SHA-1 of `"<type name> <decimal length>\0" + content`; `TypeName` returns `commit`, `tree`, `blob` or `tag`

**`tests/Darkraise.Tests/Git/CatFileOracle.cs`** (Task 4)
- `internal static class CatFileOracle { static Task<RepositoryLayout> LayoutAsync(GitTestEnvironment environment, string path); static Task<IReadOnlyList<string>> ListAllAsync(GitTestEnvironment environment, string repository); static Task<IReadOnlyDictionary<string, GitObject>> ReadAllAsync(GitTestEnvironment environment, string repository); static Task<int> AssertMatchesGitAsync(GitTestEnvironment environment, string repository, Func<string, GitObject?> read); static GitObjectType ParseType(string name); }` — `ListAllAsync` is `cat-file --batch-all-objects` (alternates included); `AssertMatchesGitAsync` asserts `read` returns git's type and exact bytes for every object and returns the object count

**`src/Darkraise/Git/Objects/LooseObjectReader.cs`** (Task 5)
- `internal static class LooseObjectReader { static GitObject? TryRead(string objectsDirectory, string hex); }` — `hex` is 40 lower-case digits; null when the file or its fan-out directory is absent; `InvalidDataException` for corrupt content

**`src/Darkraise/Git/Objects/ObjectDatabase.cs`** (Task 6; Task 10 adds the cache members)
- `public sealed class ObjectDatabase { static ObjectDatabase Open(RepositoryLayout layout); ObjectReadSession OpenSession(); internal IReadOnlyList<string> Directories; }` — `Open` throws `NotSupportedException` for SHA-256 and resolves `<common dir>/objects` through `ObjectDirectories.Resolve`
- Task 10 adds `internal const long DefaultDeltaBaseCacheLimit = 32 MiB` and `internal ObjectReadSession OpenSession(long deltaBaseCacheLimit)`

**`src/Darkraise/Git/Objects/ObjectReadSession.cs`** (Task 6; Task 10 rewrites it)
- `public sealed class ObjectReadSession : IDisposable { bool TryRead(string sha, [NotNullWhen(true)] out GitObject? obj); void Dispose(); }` — not thread-safe; false for an object that is not present; every object it returns has passed `ObjectId.Verify` against the requested id, and `InvalidDataException` is thrown for corrupt data or a failed verification; `ArgumentException` for a malformed id; `ObjectDisposedException` after `Dispose` (which is idempotent)
- Task 10 adds `internal const int MaxDeltaChainLength = 10_000`, `internal DeltaBaseCache Cache`, `internal IReadOnlyList<PackFile> Packs`. Lookup order: every pack of every resolved directory (the last pack that hit first), then loose files in every directory, then a rescan for `*.idx` files not opened yet and a second pack lookup. An index whose pack cannot be opened is not remembered, so a later rescan retries it.

**`src/Darkraise/Git/Objects/PackIndex.cs`** (Task 7)
- `internal sealed class PackIndex { int Count; int LargeOffsetCount; ReadOnlySpan<byte> PackChecksum; static PackIndex Read(string path); static PackIndex Parse(byte[] data, string path); bool TryFindOffset(ReadOnlySpan<byte> id, out long offset); ReadOnlySpan<byte> Name(int index); uint CrcAt(int index); long OffsetAt(int index); }` — version 2 only; `Parse` throws `InvalidDataException` for any other version, a wrong length, a decreasing fanout, a trailing SHA-1 that does not match the bytes before it, ids out of ascending order or outside their fanout bucket, or an offset pointing past the 64-bit table; `LargeOffsetCount` counts entries stored in the 64-bit table

**`tests/Darkraise.Tests/Git/ObjectFixtures.cs`** (Task 7)
- `internal static class ObjectFixtures { static Task<string> CreateEditedFileRepositoryAsync(GitTestEnvironment environment, string name, int revisions, int seed = 1); static string PackDirectory(string repository); static IReadOnlyList<string> IndexPaths(string repository); static Task<int> MaxChainLengthAsync(GitTestEnvironment environment, string repository, string indexPath); }` — the repository has `revisions` commits on `main` rewriting `big.txt` (200 lines, 3 random line edits each) plus annotated tag `v1`, all in exactly one pack, `main` checked out; `IndexPaths` lists every `*.idx` in `objects/pack`, ordinal order

**`src/Darkraise/Git/Objects/PackFile.cs`** (Task 8)
- `internal enum PackEntryKind { Commit = 1, Tree = 2, Blob = 3, Tag = 4, OffsetDelta = 6, ReferenceDelta = 7 }`
- `internal readonly record struct PackEntryHeader(PackEntryKind Kind, long Size, long DataOffset, long BaseOffset, byte[]? BaseId) { bool IsDelta; }` — `Size` is the inflated size of the entry's own data (the delta's size for a delta); `BaseOffset` is set for `OffsetDelta`, `BaseId` for `ReferenceDelta`
- `internal sealed class PackFile : IDisposable { string PackPath; PackIndex Index; static PackFile? TryOpen(string indexPath); bool TryFindOffset(ReadOnlySpan<byte> id, out long offset); PackEntryHeader ReadHeader(long offset); byte[] Inflate(long dataOffset, long size); void Dispose(); }` — `TryOpen` returns null when the index or pack is missing, reads the index whole, keeps one pack handle, and throws `InvalidDataException` when the pack header, object count or trailer checksum disagrees with the index

**`src/Darkraise/Git/Objects/DeltaBaseCache.cs`** (Task 9)
- `internal sealed class DeltaBaseCache(long limit) { long Limit; long Size; int Count; bool TryGet(PackFile pack, long offset, out GitObjectType type, out byte[] data); void Add(PackFile pack, long offset, GitObjectType type, byte[] data); void Clear(); }` — least-recently-used, keyed by pack instance and offset, `Size` never exceeds `Limit`, an entry larger than `Limit` is not stored

## Assumptions (evidence)

- Git 2.53.0.windows.2 is installed (`git --version`, run 2026-10-05).
- Plan F0 has not been executed yet: darkraise-framework `master` (HEAD `aa5cd851`) holds only the F0 plan and the old `src/Darkraise/Git/Git*.cs` files (checked 2026-10-05). This plan builds on the code F0's plan specifies. Task 1 Step 1 stops if F0 is not merged.
- Every code block in this plan was compiled and run on 2026-10-05 in a scratch project outside any repository, together with F0's plan code for `GitExecutable`, `GitRunnerOptions`, `GitEnvironment`, `JobObject`, `GitProgress`, `GitInvocation`, `GitRunner`, `RepositoryLayout`, `RepositoryLocator` and `GitTestEnvironment`, extracted from F0's plan text. The plan's code blocks are generated from those same files, not retyped. With `IsAotCompatible=true` the build had no warnings. The final state passed 115 tests; the Task 9 state (Task 6's loose-only session, before Task 10) passed 100. The expected counts in each task come from that run. Evidence: `.superpowers/sdd/2026-10-05-darkraise-git-objects-v0.1b/verification/` (git-ignored) holds both source trees (`final/`, `task9/`), the F0 extractor and plan generator scripts, and the test and mutation logs. Task 12 re-runs everything in the real repository.
- Mutation checks, same scratch project, 2026-10-05, logged in `verification/mutations.log`: opening packs with `FileShare.Read` makes `Git_gc_deletes_packs_a_session_holds_open` and `The_open_pack_can_still_be_deleted_by_another_process` fail. Removing the rescan-on-miss makes `Git_gc_deletes_packs_a_session_holds_open` fail. Removing the `ObjectId.Verify` call makes the three identity tests fail (changed type bits, an index pointing at another object, a loose file with other content). Remembering an index before its pack opens makes `A_pack_that_reappears_is_found_by_the_same_session` fail.
- Windows handle behaviour (probe, PowerShell 7.6 on Windows 11 26300, NTFS, 2026-10-05): with `.pack` and `.idx` handles open as `FileShare.ReadWrite | FileShare.Delete`, `git gc` exits 0, the old pack files vanish from the directory listing at once, and the open handle still reads. With `FileShare.Read`, `git gc` also exits 0 but leaves the old packs on disk, which is why the gc test asserts the files are gone rather than the exit code.
- A blob-filtered clone made by git 2.53 records `remote.origin.promisor = true` and `remote.origin.partialclonefilter = blob:none`, writes `*.promisor` files beside its packs, and sets no `extensions.partialClone` (probe, 2026-10-05). Lazy fetching of a missing blob (probe, 2026-10-05) works with `promisor` values `true`, `true` then `false`, or only a `partialclonefilter`. It fails only when neither marks the remote. So a later `false` does not unmark a remote, and a filter alone marks it, and `Check` follows both rules. Every `ConfigDeclaresPromisor` theory row was checked against `git config --file <f> --type=bool --get-all` on 2026-10-05: tab before a quoted subsection, `2`, `1k`, a backslash-newline continuation, quoted values, `#`/`;` comments, empty values and old-style `[remote.origin]`. `Check` reads the common-dir config, `config.worktree`, and every included file. It does not read global or system config: a promisor remote declared only there is not detected (accepted gap, as a partial clone always writes its remote into the repository config).
- `multi-pack-index write --incremental` creates `objects/pack/multi-pack-index.d/multi-pack-index-chain` plus `.midx` layers; a plain `multi-pack-index write` creates `objects/pack/multi-pack-index` and keeps every per-pack `.idx` (probe, 2026-10-05). This plan never reads multi-pack-index or commit-graph files (plan F2 owns them); it finds every object through the per-pack `.idx` files, and Task 10 tests that with a multi-pack-index present.
- Alternates (probe, 2026-10-05): through a chain of bare repositories, git resolves six nested levels and prints `ignoring alternate object stores, nesting too deep` at the seventh. `count-objects -v` lists one `alternate:` line per store, in depth-first order. A two-store cycle terminates. `#` comment lines and absolute forward-slash paths are accepted.
- git loads every `*.idx` in `objects/pack`, not only `pack-*.idx`: after deleting the original pack, `cat-file --batch-all-objects` still reads a pack written as `forced-<hash>.pack` (scratch test `Large_index_offsets_resolve`, 2026-10-05). `ObjectReadSession` scans `*.idx` to match.
- `git fast-import` explodes an import below `fastimport.unpackLimit` (default 100 objects) into loose objects (scratch test, 2026-10-05). `ObjectFixtures` passes `-c fastimport.unpackLimit=0`, so every fixture starts in exactly one pack.
- Reference deltas: `git -c repack.useDeltaBaseOffset=false repack -adf` writes only type-7 delta entries, and `pack-objects` without `--delta-base-offset` does too (probe parsing pack entry headers, 2026-10-05). A `fetch` with `-c fetch.unpackLimit=1` keeps the received thin pack; `index-pack --fix-thin` appends the missing base after the reference delta that uses it (probe: 16-object pack, one type-7 entry, 2026-10-05).
- `pack-objects --index-version=2,512` stores every entry past byte 512 in the 64-bit offset table (probe: 176 of 180 entries, 2026-10-05). `git show-index` prints `<offset> <sha> (<crc32>)` per entry.
- `git verify-pack -v` prints `<sha> <type> <size> <size-in-pack> <offset> [<depth> <base-sha>]`. For a delta, `<type>` is the resolved type and `<size>` is the size of the delta itself, which equals the size in the pack entry header (probe comparing parsed headers, 2026-10-05).
- Deep chains: 60 revisions of a 200-line file with 3 random line edits each, repacked with `--depth=50 --window=250`, reach chain length 38 (probe, 2026-10-05). Appending lines instead yields chain length 1, because every version deltifies against the newest. The 120-revision fixture passes the `>= 30` assertion in Task 10.
- git documentation installed with 2.53 (`share/doc/git-doc`): pack index version 2 is the default and version 1 is "legacy ... used by Git versions prior to 1.5.2" (`pack.indexVersion`); `core.deltaBaseCacheLimit` defaults to 96 MiB; the maximum `--depth` is 4095 (`git-pack-objects`). This plan rejects version 1 indexes as `InvalidDataException` (callers fall back, spec 6.1 "any object the reader rejects"), defaults the delta-base cache to 32 MiB per session, and treats a chain longer than 10,000 as corruption or a reference-delta cycle.
- `Reftable` decision: the program contracts list `Reftable` in `ObjectStoreUnsupportedReason` without saying when `Check` returns it, and spec 6.1 does not list reftable among the CLI fallback reasons. Objects themselves read fine in a reftable repository, but `refs/replace/*` cannot be listed from a reftable without parsing it, and `Check` must not start git (contract). `Check` therefore returns `Reftable` for reftable repositories, after `Sha256` and `PartialClone`. Consequence for plan F2: reftable repositories use `git log`. The program contracts (section 3, F1) were amended on 2026-10-05 to say exactly this.
- Every object `TryRead` returns is re-hashed and compared with the requested id (`ObjectId.Verify`). That is the guarantee against corruption that still inflates cleanly: changed type bits, a changed delta-base id or distance, an index entry pointing at another object, or a loose file holding other content. The cost is one SHA-1 over each returned object, about 12 MB for 50,000 commits of ~250 bytes. Index files are also checked whole when opened (trailing SHA-1, id order, fanout buckets), and packs are checked against their index (header, count, trailer).
- Plan review round 1 (Codex `gpt-6-astra / xhigh`, `plan-review-round-1.json` in this plan's workspace) raised 2 Critical and 14 Important findings. Both Criticals (tampered index or entry bytes returning the wrong object) are fixed by the identity check above, the index checksum and ordering checks, and the tamper tests in Tasks 7 and 10. The rest are fixed in place, except these, rejected with reasons. (1) Per-entry CRC-32 validation in `PackFile`: identity verification is strictly stronger for every object returned, and a corrupt intermediate delta base changes the final object, so it is caught too. (2) Strict zlib trailer validation: a loose object whose payload is complete but whose Adler-32 trailer is missing still yields correct bytes, and the identity check rejects any other content. (3) Resolving junctions and symbolic links in alternate paths (git realpath-normalizes them): this matters only for an alternate reached through a link that itself holds a relative alternate. The failure mode there is a missed store, so `TryRead` returns false and the caller falls back to the CLI; it never returns wrong data. (4) "A later `promisor = false` overrides an earlier true": git does not behave that way (lazy-fetch probe above). Round 1 scored assumptions 13 (borderline). Decision: the scratch evidence is now retained in the workspace and cited by path, and every finding was fixed or answered here. The planner ran no later round, because later rounds need a ruling seat it cannot dispatch.
- A miss rescans the pack directories. Plan F2 cuts shallow parents before lookups, so repeated misses are not expected on the hot path.
- `plan-lint` may warn that the Execution line disputes the majority rule (1 of 12 tasks is heavy); the subagent mode follows the repository's standing rule quoted on the Execution line, exactly as plan F0 does.

## Task index

1. Alternate object directories
2. Object store support check
3. Delta application
4. Object values and the cat-file oracle
5. Loose object reader
6. Object database and read session
7. Pack index reader
8. Pack entry reader
9. Delta base cache
10. Packed reads in the session
11. git gc while a session is open
12. Documentation and final verification

---

### Task 1: Alternate object directories

**Files:**
- Create: `src/Darkraise/Git/Objects/ObjectDirectories.cs`
- Test: `tests/Darkraise.Tests/Git/ObjectDirectoriesTests.cs`

**Interfaces:**
- Consumes: `GitTestEnvironment` (F0 Task 6)
- Produces: `ObjectDirectories` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Confirm F0 is merged and create the branch**

Run this as one Bash call. Each check exits before the branch is created:

```bash
cd D:/Repositories/Personal/darkraise-framework || exit 1
test -z "$(git status --porcelain)" || { echo "STOP: the working tree is not clean"; exit 1; }
git switch -q master || exit 1
test -f src/Darkraise/Git/Layout/RepositoryLocator.cs && test -f tests/Darkraise.Tests/Git/GitTestEnvironment.cs \
  || { echo "STOP: F0's code is not on master"; exit 1; }
if git rev-parse -q --verify feat/git-engine-v0.1a >/dev/null; then
  git merge-base --is-ancestor feat/git-engine-v0.1a master || { echo "STOP: feat/git-engine-v0.1a is not merged into master"; exit 1; }
fi
git switch -c feat/git-objects-v0.1b master && echo "READY"
```

Expected: `READY`. Any `STOP:` line means stop and report it: the repository's standing rule forbids cutting a branch off a stale `master`.

- [ ] **Step 2: Record the test-suite baseline**

Run the full suite on the untouched starting commit and keep its log (`.superpowers/` is git-ignored). Run it as a background task and wait for it to finish before Step 3: a test file added mid-run breaks the baseline build, and parallel `tools/test.sh` runs kill each other's test hosts.

```bash
mkdir -p .superpowers/sdd/2026-10-05-darkraise-git-objects-v0.1b
tools/test.sh > .superpowers/sdd/2026-10-05-darkraise-git-objects-v0.1b/baseline-test.log 2>&1
tail -5 .superpowers/sdd/2026-10-05-darkraise-git-objects-v0.1b/baseline-test.log
```

Expected: the log ends with the test summary. Any failures listed there are pre-existing; Task 12 compares against this file.

- [ ] **Step 3: Write the failing test**

Create `tests/Darkraise.Tests/Git/ObjectDirectoriesTests.cs`:

```csharp
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class ObjectDirectoriesTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // git count-objects -v prints one "alternate: <path>" line per alternate it loaded, in its own order.
    private async Task<List<string>> GitAlternatesAsync(string repository)
    {
        var output = await _environment.GitAsync(repository, "count-objects", "-v");
        return output
            .Split('\n')
            .Where(line => line.StartsWith("alternate: ", StringComparison.Ordinal))
            .Select(line => ObjectDirectories.Normalize(line["alternate: ".Length..]))
            .ToList();
    }

    private static void WriteAlternates(string objectsDirectory, string content) =>
        File.WriteAllText(Path.Combine(objectsDirectory, "info", "alternates"), content);

    [Fact]
    public async Task A_repository_without_alternates_resolves_to_its_own_objects_directory()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var objects = Path.Combine(repository, ".git", "objects");

        var directories = ObjectDirectories.Resolve(objects);

        Assert.Equal(new[] { ObjectDirectories.Normalize(objects) }, directories);
        Assert.Empty(await GitAlternatesAsync(repository));
    }

    [Fact]
    public async Task A_shared_clone_lists_its_source_after_itself()
    {
        var source = await _environment.InitRepositoryAsync("source");
        await _environment.CommitFileAsync(source, "a.txt", "a", "first");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--shared", source, clone);

        var directories = ObjectDirectories.Resolve(Path.Combine(clone, ".git", "objects"));

        Assert.Equal(ObjectDirectories.Normalize(Path.Combine(clone, ".git", "objects")), directories[0]);
        Assert.Equal(await GitAlternatesAsync(clone), directories.Skip(1));
        Assert.Equal(ObjectDirectories.Normalize(Path.Combine(source, ".git", "objects")), directories[1]);
    }

    [Fact]
    public async Task Nested_alternates_stop_at_the_depth_git_stops_at()
    {
        var stores = new List<string>();
        for (var i = 0; i <= 8; i++)
            stores.Add(await _environment.InitRepositoryAsync($"a{i}.git", "--bare"));
        for (var i = 0; i < 8; i++)
            WriteAlternates(Path.Combine(stores[i], "objects"), $"../../a{i + 1}.git/objects\n");

        var fromFirst = ObjectDirectories.Resolve(Path.Combine(stores[0], "objects"));
        var fromThird = ObjectDirectories.Resolve(Path.Combine(stores[2], "objects"));

        // a0 reaches a1..a6 (six levels); a2 reaches a3..a8.
        Assert.Equal(7, fromFirst.Count);
        Assert.Equal(await GitAlternatesAsync(stores[0]), fromFirst.Skip(1));
        Assert.Equal(7, fromThird.Count);
        Assert.Equal(await GitAlternatesAsync(stores[2]), fromThird.Skip(1));
    }

    [Fact]
    public async Task A_cycle_between_two_stores_terminates()
    {
        var first = await _environment.InitRepositoryAsync("c1.git", "--bare");
        var second = await _environment.InitRepositoryAsync("c2.git", "--bare");
        WriteAlternates(Path.Combine(first, "objects"), "../../c2.git/objects\n");
        WriteAlternates(Path.Combine(second, "objects"), "../../c1.git/objects\n");

        var directories = ObjectDirectories.Resolve(Path.Combine(first, "objects"));

        Assert.Equal(2, directories.Count);
        Assert.Equal(await GitAlternatesAsync(first), directories.Skip(1));
    }

    [Fact]
    public async Task Comments_blank_lines_missing_stores_and_quoted_paths_follow_git()
    {
        var main = await _environment.InitRepositoryAsync("main.git", "--bare");
        var spaced = await _environment.InitRepositoryAsync("with space.git", "--bare");
        var absolute = await _environment.InitRepositoryAsync("absolute.git", "--bare");
        WriteAlternates(
            Path.Combine(main, "objects"),
            "# a comment\n\n../../missing.git/objects\n\"../../with space.git/objects\"\n"
                + Path.Combine(absolute, "objects").Replace('\\', '/')
                + "\n"
        );

        var directories = ObjectDirectories.Resolve(Path.Combine(main, "objects"));

        Assert.Equal(
            new[]
            {
                ObjectDirectories.Normalize(Path.Combine(spaced, "objects")),
                ObjectDirectories.Normalize(Path.Combine(absolute, "objects")),
            },
            directories.Skip(1)
        );
        Assert.Equal(await GitAlternatesAsync(main), directories.Skip(1));
    }

    [Theory]
    [InlineData("\"plain\"", "plain")]
    [InlineData("\"tab\\there\"", "tab\there")]
    [InlineData("\"quote\\\"and\\\\slash\"", "quote\"and\\slash")]
    [InlineData("\"caf\\303\\251\"", "café")]
    public void TryUnquote_decodes_c_style_escapes(string quoted, string expected)
    {
        Assert.True(ObjectDirectories.TryUnquote(quoted, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("\"unterminated")]
    [InlineData("\"bad \\q escape\"")]
    [InlineData("\"short \\30\"")]
    public void TryUnquote_rejects_malformed_input(string quoted)
    {
        Assert.False(ObjectDirectories.TryUnquote(quoted, out _));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 4: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.ObjectDirectoriesTests`
Expected: build fails with CS0103 (`ObjectDirectories` does not exist in the current context).

- [ ] **Step 5: Write the implementation**

Create `src/Darkraise/Git/Objects/ObjectDirectories.cs`:

```csharp
using System.Text;

namespace Darkraise.Git.Objects;

internal static class ObjectDirectories
{
    // git ignores an alternates file read deeper than this (probe: six nested levels resolve, a seventh does not).
    internal const int MaxAlternateDepth = 5;

    public static IReadOnlyList<string> Resolve(string objectsDirectory)
    {
        ArgumentNullException.ThrowIfNull(objectsDirectory);

        var primary = Normalize(objectsDirectory);
        var directories = new List<string> { primary };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { primary };
        Visit(primary, depth: 0, directories, seen);
        return directories;
    }

    private static void Visit(string directory, int depth, List<string> directories, HashSet<string> seen)
    {
        if (depth > MaxAlternateDepth)
            return;

        var content = ReadShared(Path.Combine(directory, "info", "alternates"));
        if (content is null)
            return;

        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#')
                continue;
            if (line[0] == '"' && !TryUnquote(line, out line))
                continue;

            var candidate = Normalize(Path.IsPathFullyQualified(line) ? line : Path.Combine(directory, line));
            if (!Directory.Exists(candidate) || !seen.Add(candidate))
                continue;

            directories.Add(candidate);
            Visit(candidate, depth + 1, directories, seen);
        }
    }

    // A line starting with a double quote is a C-style quoted path (\" \\ \t \n and \ooo octal bytes).
    internal static bool TryUnquote(string quoted, out string value)
    {
        value = quoted;
        var source = Encoding.UTF8.GetBytes(quoted);
        if (source.Length < 2 || source[0] != (byte)'"' || source[^1] != (byte)'"')
            return false;

        var bytes = new List<byte>(source.Length);
        for (var i = 1; i < source.Length - 1; i++)
        {
            var current = source[i];
            if (current != (byte)'\\')
            {
                bytes.Add(current);
                continue;
            }

            if (++i >= source.Length - 1)
                return false;
            var escape = source[i];
            if (escape is >= (byte)'0' and <= (byte)'3')
            {
                if (i + 2 >= source.Length - 1 || !IsOctal(source[i + 1]) || !IsOctal(source[i + 2]))
                    return false;
                bytes.Add((byte)(((escape - '0') << 6) | ((source[i + 1] - '0') << 3) | (source[i + 2] - '0')));
                i += 2;
                continue;
            }

            byte? simple = escape switch
            {
                (byte)'a' => 0x07,
                (byte)'b' => 0x08,
                (byte)'f' => 0x0C,
                (byte)'n' => 0x0A,
                (byte)'r' => 0x0D,
                (byte)'t' => 0x09,
                (byte)'v' => 0x0B,
                (byte)'\\' => (byte)'\\',
                (byte)'"' => (byte)'"',
                _ => null,
            };
            if (simple is null)
                return false;
            bytes.Add(simple.Value);
        }

        value = Encoding.UTF8.GetString(bytes.ToArray());
        return true;

        static bool IsOctal(byte b) => b is >= (byte)'0' and <= (byte)'7';
    }

    internal static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    // Sharing Delete keeps this read from blocking git while it rewrites the file.
    internal static string? ReadShared(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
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

- [ ] **Step 6: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.ObjectDirectoriesTests`
Expected: PASS, 12 tests (5 facts, 4 + 3 theory rows). `Nested_alternates_stop_at_the_depth_git_stops_at` and the other git cross-checks compare against `git count-objects -v`, so they fail if the depth limit, ordering or skipping rules drift from git's.

- [ ] **Step 7: Commit**

```bash
csharpier format src/Darkraise/Git/Objects/ObjectDirectories.cs tests/Darkraise.Tests/Git/ObjectDirectoriesTests.cs
git add src/Darkraise/Git/Objects/ObjectDirectories.cs tests/Darkraise.Tests/Git/ObjectDirectoriesTests.cs
git commit -m "feat(git): resolve alternate object directories"
```

---

### Task 2: Object store support check

**Files:**
- Create: `src/Darkraise/Git/Objects/ObjectStoreSupport.cs`
- Test: `tests/Darkraise.Tests/Git/ObjectStoreSupportTests.cs`

**Interfaces:**
- Consumes: `ObjectDirectories` (Task 1); `RepositoryLayout`, `ObjectFormat`, `RefStorage`, `RepositoryLocator` (F0 Task 7); `GitTestEnvironment` (F0 Task 6)
- Produces: `ObjectStoreUnsupportedReason`, `ObjectStoreSupport` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/ObjectStoreSupportTests.cs`:

```csharp
using Darkraise.Git.Layout;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class ObjectStoreSupportTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<ObjectStoreUnsupportedReason> CheckAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return ObjectStoreSupport.Check(result.Layout);
    }

    private async Task<string> RepositoryWithTwoCommitsAsync(string name = "repo")
    {
        var repository = await _environment.InitRepositoryAsync(name);
        await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        await _environment.CommitFileAsync(repository, "a.txt", "2", "two");
        return repository;
    }

    [Fact]
    public async Task A_repository_with_two_packs_a_multi_pack_index_and_a_commit_graph_is_supported()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        await _environment.GitAsync(repository, "repack", "-adq");
        await _environment.CommitFileAsync(repository, "a.txt", "3", "three");
        await _environment.GitAsync(repository, "repack", "-dq");
        await _environment.GitAsync(repository, "multi-pack-index", "write");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");

        Assert.True(File.Exists(Path.Combine(repository, ".git", "objects", "pack", "multi-pack-index")));
        Assert.Equal(ObjectStoreUnsupportedReason.None, await CheckAsync(repository));
    }

    [Fact]
    public async Task A_sha256_repository_is_reported()
    {
        var repository = await _environment.InitRepositoryAsync("sha256", "--object-format=sha256");

        Assert.Equal(ObjectStoreUnsupportedReason.Sha256, await CheckAsync(repository));
    }

    [Fact]
    public async Task A_blob_filtered_clone_is_a_partial_clone()
    {
        var source = await RepositoryWithTwoCommitsAsync("source");
        await _environment.GitAsync(source, "config", "uploadpack.allowFilter", "true");
        var clone = Path.Combine(_environment.Root, "partial");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--no-local", "--filter=blob:none", source, clone);

        Assert.Equal(ObjectStoreUnsupportedReason.PartialClone, await CheckAsync(clone));
    }

    [Fact]
    public async Task The_legacy_partial_clone_extension_is_a_partial_clone()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        await _environment.GitAsync(repository, "config", "extensions.partialClone", "origin");

        Assert.Equal(ObjectStoreUnsupportedReason.PartialClone, await CheckAsync(repository));
    }

    [Fact]
    public async Task A_promisor_pack_in_an_alternate_is_a_partial_clone()
    {
        var source = await RepositoryWithTwoCommitsAsync("source");
        await _environment.GitAsync(source, "repack", "-adq");
        var pack = Directory.GetFiles(Path.Combine(source, ".git", "objects", "pack"), "pack-*.pack").Single();
        File.WriteAllText(Path.ChangeExtension(pack, ".promisor"), string.Empty);
        var clone = Path.Combine(_environment.Root, "shared");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--shared", source, clone);

        Assert.Equal(ObjectStoreUnsupportedReason.PartialClone, await CheckAsync(clone));
    }

    [Fact]
    public async Task A_promisor_remote_in_an_included_file_is_a_partial_clone()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        File.WriteAllText(Path.Combine(repository, ".git", "extra.cfg"), "[remote \"origin\"]\n\tpromisor = true\n");
        await _environment.GitAsync(repository, "config", "include.path", "extra.cfg");

        Assert.Equal("true", await _environment.GitAsync(repository, "config", "--get", "remote.origin.promisor"));
        Assert.Equal(ObjectStoreUnsupportedReason.PartialClone, await CheckAsync(repository));
    }

    [Fact]
    public async Task A_promisor_remote_in_the_worktree_config_is_a_partial_clone()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        await _environment.GitAsync(repository, "config", "extensions.worktreeConfig", "true");
        await _environment.GitAsync(repository, "config", "--worktree", "remote.origin.promisor", "true");

        Assert.True(File.Exists(Path.Combine(repository, ".git", "config.worktree")));
        Assert.Equal(ObjectStoreUnsupportedReason.PartialClone, await CheckAsync(repository));
    }

    // Each expectation was checked against git 2.53 on 2026-10-05: git config --type=bool for the value
    // syntax, and lazy fetching in a blob-filtered clone for "a later false does not unmark a remote".
    [Theory]
    [InlineData("[remote \"origin\"]\n\turl = x\n\tpromisor = true\n", true)]
    [InlineData("[Remote \"origin\"]\n\tPromisor\n", true)]
    [InlineData("[remote.origin]\n\tpromisor = yes ; trailing comment\n", true)]
    [InlineData("[remote\t\"origin\"]\n\tpromisor = on\n", true)]
    [InlineData("[remote \"origin\"] promisor = true\n", true)]
    [InlineData("[remote \"origin\"]\n\tpromisor = 2\n", true)]
    [InlineData("[remote \"origin\"]\n\tpromisor = 1k\n", true)]
    [InlineData("[remote \"origin\"]\n\tpromisor = tr\\\nue\n", true)]
    [InlineData("[remote \"origin\"]\n\tpromisor = \"true\" # comment\n", true)]
    [InlineData("[remote \"origin\"]\n\tpromisor = true\n\tpromisor = false\n", true)]
    [InlineData("[remote \"origin\"]\n\tpartialclonefilter = blob:none\n", true)]
    [InlineData("[extensions]\n\tpartialClone = origin\n", true)]
    [InlineData("[remote \"origin\"]\n\tpromisor = false\n", false)]
    [InlineData("[remote \"origin\"]\n\tpromisor = 0\n", false)]
    [InlineData("[remote \"origin\"]\n\tpromisor =\n", false)]
    [InlineData("[remote \"origin\"]\n\turl = \"x # y\"\n\tpromisor = no # trailing\n", false)]
    [InlineData("[extensions]\n\tpartialClone =\n", false)]
    [InlineData("[core]\n\tpromisor = true\n", false)]
    [InlineData("# [remote \"origin\"] promisor = true\n[core]\n\tbare = false\n", false)]
    public void ConfigDeclaresPromisor_follows_git_config_syntax(string config, bool expected)
    {
        Assert.Equal(expected, ObjectStoreSupport.ConfigDeclaresPromisor(config));
    }

    [Fact]
    public async Task A_reftable_repository_is_reported()
    {
        var repository = await _environment.InitRepositoryAsync("reftable", "--ref-format=reftable");
        await _environment.CommitFileAsync(repository, "a.txt", "1", "one");

        Assert.Equal(ObjectStoreUnsupportedReason.Reftable, await CheckAsync(repository));
    }

    [Fact]
    public async Task Replace_refs_are_found_loose_and_packed()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        await _environment.GitAsync(repository, "replace", "HEAD~1", "HEAD");

        var loose = await CheckAsync(repository);
        await _environment.GitAsync(repository, "pack-refs", "--all");
        var packed = await CheckAsync(repository);

        Assert.Equal(ObjectStoreUnsupportedReason.ReplaceRefs, loose);
        Assert.Empty(Directory.GetFiles(Path.Combine(repository, ".git", "refs", "replace")));
        Assert.Equal(ObjectStoreUnsupportedReason.ReplaceRefs, packed);
    }

    [Fact]
    public async Task A_linked_worktree_sees_the_shared_replace_refs()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        var worktree = Path.Combine(_environment.Root, "wt");
        await _environment.GitAsync(repository, "worktree", "add", "-q", worktree, "-b", "wt");
        await _environment.GitAsync(repository, "replace", "HEAD~1", "HEAD");

        Assert.Equal(ObjectStoreUnsupportedReason.ReplaceRefs, await CheckAsync(worktree));
    }

    [Fact]
    public async Task A_grafts_file_is_reported()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        File.WriteAllText(Path.Combine(repository, ".git", "info", "grafts"), head + "\n");

        Assert.Equal(ObjectStoreUnsupportedReason.Grafts, await CheckAsync(repository));
    }

    [Fact]
    public async Task An_incremental_multi_pack_index_chain_is_reported()
    {
        var repository = await RepositoryWithTwoCommitsAsync();
        await _environment.GitAsync(repository, "repack", "-adq");
        await _environment.GitAsync(repository, "multi-pack-index", "write", "--incremental");

        Assert.Equal(ObjectStoreUnsupportedReason.IncrementalMultiPackIndex, await CheckAsync(repository));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.ObjectStoreSupportTests`
Expected: build fails with CS0103/CS0246 (`ObjectStoreSupport` / `ObjectStoreUnsupportedReason` could not be found).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Objects/ObjectStoreSupport.cs`:

```csharp
using System.Globalization;
using System.Text;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Objects;

public enum ObjectStoreUnsupportedReason
{
    None,
    Sha256,
    PartialClone,
    ReplaceRefs,
    Grafts,
    IncrementalMultiPackIndex,
    Reftable,
}

public static class ObjectStoreSupport
{
    // git's own include depth limit.
    private const int MaxIncludeDepth = 10;

    public static ObjectStoreUnsupportedReason Check(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        if (layout.ObjectFormat == ObjectFormat.Sha256)
            return ObjectStoreUnsupportedReason.Sha256;

        var objectDirectories = ObjectDirectories.Resolve(Path.Combine(layout.CommonDir, "objects"));
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (
            ConfigFileDeclaresPromisor(Path.Combine(layout.CommonDir, "config"), 0, visited)
            || ConfigFileDeclaresPromisor(Path.Combine(layout.GitDir, "config.worktree"), 0, visited)
            || objectDirectories.Any(HasPromisorPack)
        )
            return ObjectStoreUnsupportedReason.PartialClone;

        // Replace refs cannot be listed from a reftable without parsing it, and this check never starts git.
        if (layout.RefStorage == RefStorage.Reftable)
            return ObjectStoreUnsupportedReason.Reftable;

        if (HasReplaceRefs(layout.CommonDir))
            return ObjectStoreUnsupportedReason.ReplaceRefs;

        if (File.Exists(Path.Combine(layout.CommonDir, "info", "grafts")))
            return ObjectStoreUnsupportedReason.Grafts;

        if (objectDirectories.Any(HasIncrementalMultiPackIndex))
            return ObjectStoreUnsupportedReason.IncrementalMultiPackIndex;

        return ObjectStoreUnsupportedReason.None;
    }

    internal readonly record struct ConfigEntry(string Section, string? Subsection, string Key, string? Value);

    internal static bool ConfigDeclaresPromisor(string? config) => config is not null && DeclaresPromisor(ParseConfig(config));

    // git marks a remote as a promisor when any of its promisor values is true (a later false does not
    // unmark it) or when it has a partial-clone filter; older clones set extensions.partialClone instead.
    private static bool DeclaresPromisor(IReadOnlyList<ConfigEntry> entries) =>
        entries.Any(entry =>
            (
                entry.Section == "remote"
                && entry.Subsection is not null
                && (
                    (entry.Key == "promisor" && IsTrue(entry.Value))
                    || (entry.Key == "partialclonefilter" && !string.IsNullOrEmpty(entry.Value))
                )
            ) || (entry.Section == "extensions" && entry.Key == "partialclone" && !string.IsNullOrEmpty(entry.Value))
        );

    private static bool ConfigFileDeclaresPromisor(string path, int depth, HashSet<string> visited)
    {
        if (depth > MaxIncludeDepth || !visited.Add(ObjectDirectories.Normalize(path)))
            return false;

        var text = ObjectDirectories.ReadShared(path);
        if (text is null)
            return false;

        var entries = ParseConfig(text);
        if (DeclaresPromisor(entries))
            return true;

        foreach (var entry in entries)
        {
            if (entry.Key != "path" || entry.Section is not ("include" or "includeif") || string.IsNullOrEmpty(entry.Value))
                continue;
            // includeIf conditions are not evaluated: following every include can add a fallback, never skip one.
            if (ConfigFileDeclaresPromisor(ResolveIncludePath(path, entry.Value), depth + 1, visited))
                return true;
        }
        return false;
    }

    private static string ResolveIncludePath(string includingFile, string value)
    {
        if (value.StartsWith("~/", StringComparison.Ordinal))
        {
            var home =
                Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, value[2..]);
        }
        return Path.IsPathFullyQualified(value) ? value : Path.Combine(Path.GetDirectoryName(includingFile)!, value);
    }

    // The subset of git's config syntax these keys need: [section], [section "subsection"], [section.subsection],
    // bare keys, quoted values with \" \\ \n \t \b escapes, backslash-newline continuation, # and ; comments.
    internal static List<ConfigEntry> ParseConfig(string text)
    {
        var entries = new List<ConfigEntry>();
        var section = string.Empty;
        string? subsection = null;
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }
            if (c is '#' or ';')
            {
                SkipLine(text, ref i);
                continue;
            }
            if (c == '[')
            {
                (section, subsection) = ParseSectionHeader(text, ref i);
                continue;
            }
            if (!char.IsAsciiLetter(c))
            {
                SkipLine(text, ref i);
                continue;
            }

            var keyStart = i;
            while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '-'))
                i++;
            var key = text[keyStart..i].ToLowerInvariant();
            while (i < text.Length && text[i] is ' ' or '\t')
                i++;

            string? value = null;
            if (i < text.Length && text[i] == '=')
            {
                i++;
                value = ParseValue(text, ref i);
            }
            else
            {
                SkipLine(text, ref i);
            }
            entries.Add(new ConfigEntry(section, subsection, key, value));
        }
        return entries;
    }

    private static (string Section, string? Subsection) ParseSectionHeader(string text, ref int i)
    {
        i++;
        var nameStart = i;
        while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '-' or '.'))
            i++;
        var name = text[nameStart..i];
        string section;
        string? subsection = null;
        var dot = name.IndexOf('.');
        if (dot >= 0)
        {
            section = name[..dot].ToLowerInvariant();
            subsection = name[(dot + 1)..].ToLowerInvariant();
        }
        else
        {
            section = name.ToLowerInvariant();
        }

        while (i < text.Length && text[i] is ' ' or '\t')
            i++;
        if (i < text.Length && text[i] == '"')
        {
            i++;
            var quoted = new StringBuilder();
            while (i < text.Length && text[i] is not ('"' or '\n'))
            {
                if (text[i] == '\\' && i + 1 < text.Length)
                    i++;
                quoted.Append(text[i]);
                i++;
            }
            subsection = quoted.ToString();
            if (i < text.Length && text[i] == '"')
                i++;
        }

        while (i < text.Length && text[i] is not (']' or '\n'))
            i++;
        if (i < text.Length && text[i] == ']')
            i++;
        return (section, subsection);
    }

    private static string ParseValue(string text, ref int i)
    {
        var value = new StringBuilder();
        var pendingSpaces = 0;
        var quoted = false;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\n' || (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n'))
                break;
            if (!quoted && c is '#' or ';')
            {
                SkipLine(text, ref i);
                break;
            }
            if (!quoted && c is ' ' or '\t' or '\r')
            {
                // Whitespace outside quotes is kept only between other characters, one space per character.
                if (value.Length > 0)
                    pendingSpaces++;
                i++;
                continue;
            }

            value.Append(' ', pendingSpaces);
            pendingSpaces = 0;
            if (c == '"')
            {
                quoted = !quoted;
                i++;
                continue;
            }
            if (c == '\\' && i + 1 < text.Length)
            {
                var next = text[i + 1];
                if (next == '\n')
                {
                    i += 2;
                    continue;
                }
                if (next == '\r' && i + 2 < text.Length && text[i + 2] == '\n')
                {
                    i += 3;
                    continue;
                }
                value.Append(
                    next switch
                    {
                        'n' => '\n',
                        't' => '\t',
                        'b' => '\b',
                        _ => next,
                    }
                );
                i += 2;
                continue;
            }
            value.Append(c);
            i++;
        }
        return value.ToString();
    }

    private static void SkipLine(string text, ref int i)
    {
        while (i < text.Length && text[i] != '\n')
            i++;
    }

    // git's boolean rules: no '=' is true, an empty value is false, words are matched case-insensitively,
    // and any other value is an integer (k, m, g suffixes allowed) that is true unless zero.
    internal static bool IsTrue(string? value)
    {
        if (value is null)
            return true;
        if (value.Length == 0)
            return false;
        if (
            value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || value.Equals("on", StringComparison.OrdinalIgnoreCase)
        )
            return true;
        if (
            value.Equals("false", StringComparison.OrdinalIgnoreCase)
            || value.Equals("no", StringComparison.OrdinalIgnoreCase)
            || value.Equals("off", StringComparison.OrdinalIgnoreCase)
        )
            return false;

        var digits = value.TrimEnd('k', 'K', 'm', 'M', 'g', 'G');
        if (long.TryParse(digits, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
            return number != 0;
        // git rejects anything else as a bad boolean; treating it as true keeps the repository on the CLI.
        return true;
    }

    private static bool HasPromisorPack(string objectsDirectory)
    {
        var pack = Path.Combine(objectsDirectory, "pack");
        return Directory.Exists(pack) && Directory.EnumerateFiles(pack, "*.promisor").Any();
    }

    private static bool HasIncrementalMultiPackIndex(string objectsDirectory) =>
        File.Exists(Path.Combine(objectsDirectory, "pack", "multi-pack-index.d", "multi-pack-index-chain"));

    private static bool HasReplaceRefs(string commonDir)
    {
        var loose = Path.Combine(commonDir, "refs", "replace");
        if (
            Directory.Exists(loose)
            && Directory
                .EnumerateFiles(loose, "*", SearchOption.AllDirectories)
                .Any(file => !file.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
        )
            return true;

        var packed = ObjectDirectories.ReadShared(Path.Combine(commonDir, "packed-refs"));
        return packed is not null && packed.Contains(" refs/replace/", StringComparison.Ordinal);
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.ObjectStoreSupportTests`
Expected: PASS, 31 tests (12 facts, 19 theory rows). If only `An_incremental_multi_pack_index_chain_is_reported` fails with `git multi-pack-index write --incremental failed`, the installed git is older than 2.47: stop and report the version rather than changing the test.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Objects/ObjectStoreSupport.cs tests/Darkraise.Tests/Git/ObjectStoreSupportTests.cs
git add src/Darkraise/Git/Objects/ObjectStoreSupport.cs tests/Darkraise.Tests/Git/ObjectStoreSupportTests.cs
git commit -m "feat(git): detect stores the managed reader skips"
```

---

### Task 3: Delta application

**Files:**
- Create: `src/Darkraise/Git/Objects/DeltaApplier.cs`
- Test: `tests/Darkraise.Tests/Git/DeltaApplierTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `DeltaApplier` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

Git's delta format: two little-endian base-128 sizes (base, then result), then instructions. A byte with bit 7 set is a copy: bits 0-3 say which of four little-endian offset bytes follow, bits 4-6 which of three size bytes follow, and a size of 0 means 0x10000. A byte from 1 to 127 inserts that many literal bytes that follow it. A 0 byte is reserved and invalid.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/DeltaApplierTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class DeltaApplierTests
{
    private static readonly byte[] HelloWorld = Encoding.ASCII.GetBytes("hello world");

    [Fact]
    public void Copy_and_insert_instructions_rebuild_the_target()
    {
        // base 11, result 17; copy(0, 5); insert " there"; copy(5, 6)
        byte[] delta = [0x0B, 0x11, 0x91, 0x00, 0x05, 0x06, .. " there"u8, 0x91, 0x05, 0x06];

        var result = DeltaApplier.Apply(HelloWorld, delta);

        Assert.Equal("hello there world", Encoding.ASCII.GetString(result));
    }

    [Fact]
    public void A_copy_without_size_bytes_copies_65536_bytes()
    {
        var baseObject = new byte[0x10000];
        new Random(3).NextBytes(baseObject);
        // sizes 0x10000 as varints (80 80 04); command 0x80 = copy, offset 0, size 0 meaning 0x10000
        byte[] delta = [0x80, 0x80, 0x04, 0x80, 0x80, 0x04, 0x80];

        Assert.Equal(baseObject, DeltaApplier.Apply(baseObject, delta));
    }

    [Fact]
    public void Offset_bytes_may_be_sparse_and_multi_byte()
    {
        var baseObject = new byte[0x300];
        for (var i = 0; i < baseObject.Length; i++)
            baseObject[i] = (byte)(i * 7);
        // base 0x300 (80 06), result 0x14; copy offset 0x0201 size 0x10 (cmd 0x93); copy offset 0x0200 size 4 (cmd 0x92)
        byte[] delta = [0x80, 0x06, 0x14, 0x93, 0x01, 0x02, 0x10, 0x92, 0x02, 0x04];

        var result = DeltaApplier.Apply(baseObject, delta);

        Assert.Equal(baseObject.AsSpan(0x201, 0x10).ToArray().Concat(baseObject.AsSpan(0x200, 4).ToArray()), result);
    }

    [Fact]
    public void ReadSize_reads_little_endian_seven_bit_groups()
    {
        byte[] data = [0xE5, 0x8E, 0x26, 0x7F];
        var position = 0;

        Assert.Equal(624485UL, DeltaApplier.ReadSize(data, ref position));
        Assert.Equal(3, position);
        Assert.Equal(127UL, DeltaApplier.ReadSize(data, ref position));
    }

    [Fact]
    public void ReadSize_reads_the_largest_64_bit_value_and_rejects_overflow()
    {
        byte[] largest = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01];
        byte[] overflow = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x02];
        var position = 0;

        Assert.Equal(ulong.MaxValue, DeltaApplier.ReadSize(largest, ref position));
        Assert.Throws<InvalidDataException>(() =>
        {
            var start = 0;
            DeltaApplier.ReadSize(overflow, ref start);
        });
    }

    [Theory]
    [InlineData(new byte[] { 0x0A, 0x05, 0x05, 0x61, 0x62, 0x63, 0x64, 0x65 })] // base size 10, actual 11
    [InlineData(new byte[] { 0x0B, 0x05, 0x91, 0x08, 0x05 })] // copy 5 bytes at 8 runs past the base
    [InlineData(new byte[] { 0x0B, 0x05, 0x00 })] // reserved instruction 0
    [InlineData(new byte[] { 0x0B, 0x05, 0x05, 0x61, 0x62 })] // insert runs past the delta
    [InlineData(new byte[] { 0x0B, 0x05, 0x91, 0x00 })] // copy truncated before its size byte
    [InlineData(new byte[] { 0x0B, 0x06, 0x91, 0x00, 0x05 })] // produces 5 bytes, declares 6
    [InlineData(new byte[] { 0x0B, 0x02, 0x91, 0x00, 0x05 })] // copy overflows the declared 2-byte result
    [InlineData(new byte[] { 0x8B })] // base size varint never ends
    // base size 2^64 + 11 would wrap to 11 if the tenth byte's high bits were dropped
    [InlineData(new byte[] { 0x8B, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x02, 0x05 })]
    // result size 2^64 + 5, same wrap
    [InlineData(new byte[] { 0x0B, 0x85, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x02 })]
    public void Malformed_deltas_are_invalid_data(byte[] delta)
    {
        Assert.Throws<InvalidDataException>(() => DeltaApplier.Apply(HelloWorld, delta));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.DeltaApplierTests`
Expected: build fails with CS0103 (`DeltaApplier` does not exist in the current context).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Objects/DeltaApplier.cs`:

```csharp
namespace Darkraise.Git.Objects;

internal static class DeltaApplier
{
    public static byte[] Apply(ReadOnlySpan<byte> baseObject, ReadOnlySpan<byte> delta)
    {
        var position = 0;
        var baseSize = ReadSize(delta, ref position);
        if (baseSize != (ulong)baseObject.Length)
            throw new InvalidDataException($"Delta expects a {baseSize}-byte base but the base has {baseObject.Length} bytes.");

        var resultSize = ReadSize(delta, ref position);
        if (resultSize > (ulong)Array.MaxLength)
            throw new InvalidDataException($"Delta result of {resultSize} bytes is too large.");

        var result = new byte[(int)resultSize];
        var written = 0;
        while (position < delta.Length)
        {
            var command = delta[position++];
            if ((command & 0x80) != 0)
            {
                uint offset = 0;
                uint size = 0;
                for (var bit = 0; bit < 4; bit++)
                {
                    if ((command & (1 << bit)) != 0)
                        offset |= (uint)NextByte(delta, ref position) << (8 * bit);
                }
                for (var bit = 0; bit < 3; bit++)
                {
                    if ((command & (0x10 << bit)) != 0)
                        size |= (uint)NextByte(delta, ref position) << (8 * bit);
                }
                if (size == 0)
                    size = 0x10000;

                if ((ulong)offset + size > (ulong)baseObject.Length || size > (uint)(result.Length - written))
                    throw new InvalidDataException($"Delta copies {size} bytes at {offset} outside the base or result.");
                baseObject.Slice((int)offset, (int)size).CopyTo(result.AsSpan(written));
                written += (int)size;
            }
            else if (command != 0)
            {
                if (command > delta.Length - position || command > result.Length - written)
                    throw new InvalidDataException($"Delta inserts {command} bytes past the end of the delta or result.");
                delta.Slice(position, command).CopyTo(result.AsSpan(written));
                position += command;
                written += command;
            }
            else
            {
                throw new InvalidDataException("Delta contains the reserved instruction 0.");
            }
        }

        if (written != result.Length)
            throw new InvalidDataException($"Delta produced {written} bytes but declared {result.Length}.");
        return result;
    }

    internal static ulong ReadSize(ReadOnlySpan<byte> delta, ref int position)
    {
        ulong value = 0;
        var shift = 0;
        while (true)
        {
            var current = NextByte(delta, ref position);
            var payload = (ulong)(current & 0x7F);
            // The tenth byte lands at bit 63, so only its lowest bit fits in 64 bits.
            if (shift == 63 && payload > 1)
                throw new InvalidDataException("Delta size header overflows 64 bits.");
            value |= payload << shift;
            if ((current & 0x80) == 0)
                return value;
            shift += 7;
            if (shift > 63)
                throw new InvalidDataException("Delta size header is too long.");
        }
    }

    private static byte NextByte(ReadOnlySpan<byte> data, ref int position)
    {
        if (position >= data.Length)
            throw new InvalidDataException("Delta is truncated.");
        return data[position++];
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.DeltaApplierTests`
Expected: PASS, 15 tests (5 facts, 10 theory rows).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Objects/DeltaApplier.cs tests/Darkraise.Tests/Git/DeltaApplierTests.cs
git add src/Darkraise/Git/Objects/DeltaApplier.cs tests/Darkraise.Tests/Git/DeltaApplierTests.cs
git commit -m "feat(git): apply git binary deltas"
```

---

### Task 4: Object values and the cat-file oracle

**Files:**
- Create: `src/Darkraise/Git/Objects/GitObject.cs`
- Create: `tests/Darkraise.Tests/Git/CatFileOracle.cs`
- Test: `tests/Darkraise.Tests/Git/GitObjectTests.cs`

**Interfaces:**
- Consumes: `GitTestEnvironment` (F0 Task 6); `GitInvocation` (F0 Task 5); `RepositoryLayout`, `RepositoryLocator` (F0 Task 7)
- Produces: `GitObjectType`, `GitObject`, `ObjectId`, `CatFileOracle` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

`CatFileOracle` is the test oracle every later task uses: git's own `cat-file --batch` output, parsed as raw bytes. `ObjectId.Verify` recomputes git's object id (`SHA-1("<type> <size>\0" + content)`); Tasks 6 and 10 run it on every object a session returns.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitObjectTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class GitObjectTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public void ObjectId_round_trips_lower_and_upper_case_hex()
    {
        var hex = "0123456789abcdef0123456789abcdef01234567";

        var id = ObjectId.Parse(hex.ToUpperInvariant());

        Assert.Equal(ObjectId.Length, id.Length);
        Assert.Equal(0x01, id[0]);
        Assert.Equal(hex, ObjectId.ToHex(id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0123456789abcdef0123456789abcdef0123456")]
    [InlineData("zz23456789abcdef0123456789abcdef01234567")]
    public void ObjectId_rejects_anything_but_40_hex_digits(string sha)
    {
        Assert.Throws<ArgumentException>(() => ObjectId.Parse(sha));
    }

    [Fact]
    public void Verify_accepts_git_ids_and_rejects_another_type_or_content()
    {
        // git hash-object of "hello\n"; F0's GitRunnerTests checks the same id.
        var id = ObjectId.Parse("ce013625030ba8dba906f756967f9e9ca394464a");

        ObjectId.Verify(id, GitObjectType.Blob, "hello\n"u8);
        Assert.Throws<InvalidDataException>(() => ObjectId.Verify(id, GitObjectType.Tree, "hello\n"u8));
        Assert.Throws<InvalidDataException>(() => ObjectId.Verify(id, GitObjectType.Blob, "hello!"u8));
    }

    [Fact]
    public void Object_types_use_the_pack_type_numbers()
    {
        Assert.Equal(new[] { 1, 2, 3, 4 }, Enum.GetValues<GitObjectType>().Select(type => (int)type));
    }

    [Fact]
    public async Task The_oracle_reads_types_and_exact_bytes_from_git()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var commit = await _environment.CommitFileAsync(repository, "a.txt", "hello\r\n", "first");
        await _environment.GitAsync(repository, "tag", "-a", "v1", "-m", "tagged");
        var blob = await _environment.GitAsync(repository, "rev-parse", "HEAD:a.txt");
        var tag = await _environment.GitAsync(repository, "rev-parse", "v1");

        var objects = await CatFileOracle.ReadAllAsync(_environment, repository);

        Assert.Equal(4, objects.Count);
        Assert.Equal(GitObjectType.Commit, objects[commit].Type);
        Assert.StartsWith("tree ", Encoding.UTF8.GetString(objects[commit].Content.Span));
        Assert.Equal(GitObjectType.Blob, objects[blob].Type);
        Assert.Equal("hello\r\n"u8.ToArray(), objects[blob].Content.ToArray());
        Assert.Equal(GitObjectType.Tag, objects[tag].Type);
        foreach (var (sha, gitObject) in objects)
            ObjectId.Verify(ObjectId.Parse(sha), gitObject.Type, gitObject.Content.Span);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitObjectTests`
Expected: build fails with CS0103/CS0246 (`ObjectId`, `GitObjectType` and `CatFileOracle` could not be found).

- [ ] **Step 3: Write the value types**

Create `src/Darkraise/Git/Objects/GitObject.cs`:

```csharp
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Git.Objects;

public enum GitObjectType
{
    Commit = 1,
    Tree = 2,
    Blob = 3,
    Tag = 4,
}

public sealed record GitObject(GitObjectType Type, ReadOnlyMemory<byte> Content);

internal static class ObjectId
{
    public const int Length = 20;
    public const int HexLength = 40;

    public static byte[] Parse(string sha)
    {
        ArgumentNullException.ThrowIfNull(sha);
        if (sha.Length != HexLength)
            throw new ArgumentException($"'{sha}' is not a 40-character SHA-1 object id.", nameof(sha));
        try
        {
            return Convert.FromHexString(sha);
        }
        catch (FormatException exception)
        {
            throw new ArgumentException($"'{sha}' is not a hexadecimal object id.", nameof(sha), exception);
        }
    }

    public static string ToHex(ReadOnlySpan<byte> id) => Convert.ToHexStringLower(id);

    // An object's id is the SHA-1 of "<type> <size>\0<content>". Checking it catches every corruption that
    // still inflates cleanly: a damaged entry header, a wrong delta base, or an index pointing at another object.
    public static void Verify(ReadOnlySpan<byte> id, GitObjectType type, ReadOnlySpan<byte> content)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.ASCII.GetBytes($"{TypeName(type)} {content.Length}\0"));
        hash.AppendData(content);
        Span<byte> actual = stackalloc byte[Length];
        hash.GetHashAndReset(actual);
        if (!actual.SequenceEqual(id))
            throw new InvalidDataException($"Object {ToHex(id)} has content that hashes to {ToHex(actual)}.");
    }

    public static string TypeName(GitObjectType type) =>
        type switch
        {
            GitObjectType.Commit => "commit",
            GitObjectType.Tree => "tree",
            GitObjectType.Blob => "blob",
            GitObjectType.Tag => "tag",
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
        };
}
```

- [ ] **Step 4: Write the oracle**

Create `tests/Darkraise.Tests/Git/CatFileOracle.cs`:

```csharp
using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

// git cat-file is the oracle: every object it reports must read back with the same type and bytes.
internal static class CatFileOracle
{
    public static async Task<RepositoryLayout> LayoutAsync(GitTestEnvironment environment, string path)
    {
        var result = await RepositoryLocator.OpenAsync(environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    public static async Task<IReadOnlyList<string>> ListAllAsync(GitTestEnvironment environment, string repository)
    {
        var output = await environment.GitAsync(repository, "cat-file", "--batch-all-objects", "--batch-check=%(objectname)");
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    public static async Task<IReadOnlyDictionary<string, GitObject>> ReadAllAsync(
        GitTestEnvironment environment,
        string repository
    )
    {
        var ids = await ListAllAsync(environment, repository);
        var objects = new Dictionary<string, GitObject>(StringComparer.Ordinal);
        if (ids.Count == 0)
            return objects;

        var input = Encoding.ASCII.GetBytes(string.Join('\n', ids) + "\n");
        var result = await environment.Runner.RunAsync(
            new GitInvocation(repository, ["cat-file", "--batch"]) { StandardInput = input }
        );
        Assert.True(result.Success, result.StandardError);

        var output = result.StandardOutput;
        var position = 0;
        while (position < output.Length)
        {
            var newline = Array.IndexOf(output, (byte)'\n', position);
            var header = Encoding.ASCII.GetString(output, position, newline - position).Split(' ');
            Assert.Equal(3, header.Length);
            var size = int.Parse(header[2], CultureInfo.InvariantCulture);
            var content = output.AsSpan(newline + 1, size).ToArray();
            objects[header[0]] = new GitObject(ParseType(header[1]), content);
            position = newline + 1 + size + 1;
        }

        Assert.Equal(ids.Count, objects.Count);
        return objects;
    }

    // read returns null for an object it cannot find.
    public static async Task<int> AssertMatchesGitAsync(
        GitTestEnvironment environment,
        string repository,
        Func<string, GitObject?> read
    )
    {
        var expected = await ReadAllAsync(environment, repository);
        foreach (var (sha, gitObject) in expected)
        {
            var actual = read(sha);
            Assert.True(actual is not null, $"{sha} was not found");
            Assert.Equal(gitObject.Type, actual.Type);
            Assert.True(gitObject.Content.Span.SequenceEqual(actual.Content.Span), $"{sha} content differs from git");
        }
        return expected.Count;
    }

    public static GitObjectType ParseType(string name) =>
        name switch
        {
            "commit" => GitObjectType.Commit,
            "tree" => GitObjectType.Tree,
            "blob" => GitObjectType.Blob,
            "tag" => GitObjectType.Tag,
            _ => throw new InvalidOperationException($"Unexpected object type '{name}'."),
        };
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitObjectTests`
Expected: PASS, 8 tests (4 facts, 4 theory rows).

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Objects/GitObject.cs tests/Darkraise.Tests/Git/CatFileOracle.cs tests/Darkraise.Tests/Git/GitObjectTests.cs
git add src/Darkraise/Git/Objects/GitObject.cs tests/Darkraise.Tests/Git/CatFileOracle.cs tests/Darkraise.Tests/Git/GitObjectTests.cs
git commit -m "feat(git): add object values and a cat-file oracle"
```

---

### Task 5: Loose object reader

**Files:**
- Create: `src/Darkraise/Git/Objects/LooseObjectReader.cs`
- Test: `tests/Darkraise.Tests/Git/LooseObjectReaderTests.cs`

**Interfaces:**
- Consumes: `GitObjectType`, `GitObject`, `CatFileOracle` (Task 4); `GitTestEnvironment` (F0 Task 6)
- Produces: `LooseObjectReader` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

A loose object is `objects/<first 2 hex>/<remaining 38 hex>`, zlib-compressed, holding `<type> <decimal size>\0<content>`.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/LooseObjectReaderTests.cs`:

```csharp
using System.IO.Compression;
using System.Text;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class LooseObjectReaderTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // Commits, nested trees, a binary blob and an annotated tag, all still loose.
    private async Task<string> LooseRepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "src/app/main.txt", "first", "one");
        await File.WriteAllBytesAsync(
            Path.Combine(repository, "binary.bin"),
            Enumerable.Range(0, 256).Select(i => (byte)i).ToArray()
        );
        await _environment.GitAsync(repository, "add", "binary.bin");
        await _environment.CommitFileAsync(repository, "src/app/main.txt", "second\r\nline", "two");
        await _environment.GitAsync(repository, "tag", "-a", "v1", "-m", "release one");
        return repository;
    }

    private static string ObjectsDirectory(string repository) => Path.Combine(repository, ".git", "objects");

    [Fact]
    public async Task Every_loose_object_matches_git()
    {
        var repository = await LooseRepositoryAsync();
        Assert.Empty(Directory.GetFiles(Path.Combine(ObjectsDirectory(repository), "pack")));

        var count = await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => LooseObjectReader.TryRead(ObjectsDirectory(repository), sha)
        );

        // Two commits with their root, src and src/app trees, three blobs and the tag.
        Assert.Equal(12, count);
    }

    [Fact]
    public async Task A_missing_object_or_fanout_directory_returns_null()
    {
        var repository = await LooseRepositoryAsync();
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        var sibling = head[..2] + new string(head[2] == '0' ? '1' : '0', 38);

        Assert.Null(LooseObjectReader.TryRead(ObjectsDirectory(repository), sibling));
        Assert.Null(LooseObjectReader.TryRead(Path.Combine(_environment.Root, "nowhere"), head));
    }

    private static void ReplaceLooseObject(string repository, string sha, byte[] fileContent)
    {
        var path = Path.Combine(ObjectsDirectory(repository), sha[..2], sha[2..]);
        File.SetAttributes(path, FileAttributes.Normal);
        File.WriteAllBytes(path, fileContent);
    }

    private static byte[] Deflate(string text)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal))
            zlib.Write(Encoding.ASCII.GetBytes(text));
        return output.ToArray();
    }

    [Theory]
    [InlineData("blob 10\0short")]
    [InlineData("blob 2\0too long")]
    [InlineData("widget 5\0hello")]
    [InlineData("blob five\0hello")]
    [InlineData("no header at all")]
    [InlineData("blob 2147483647\0x")]
    public async Task A_corrupt_loose_object_is_invalid_data(string decompressed)
    {
        var repository = await LooseRepositoryAsync();
        var blob = await _environment.GitAsync(repository, "rev-parse", "HEAD:binary.bin");
        ReplaceLooseObject(repository, blob, Deflate(decompressed));

        Assert.Throws<InvalidDataException>(() => LooseObjectReader.TryRead(ObjectsDirectory(repository), blob));
    }

    [Fact]
    public async Task A_loose_object_that_is_not_zlib_is_invalid_data()
    {
        var repository = await LooseRepositoryAsync();
        var blob = await _environment.GitAsync(repository, "rev-parse", "HEAD:binary.bin");
        ReplaceLooseObject(repository, blob, Encoding.ASCII.GetBytes("this is not compressed"));

        Assert.Throws<InvalidDataException>(() => LooseObjectReader.TryRead(ObjectsDirectory(repository), blob));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.LooseObjectReaderTests`
Expected: build fails with CS0103 (`LooseObjectReader` does not exist in the current context).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Objects/LooseObjectReader.cs`:

```csharp
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Darkraise.Git.Objects;

internal static class LooseObjectReader
{
    private const int MaxHeaderLength = 32;

    public static GitObject? TryRead(string objectsDirectory, string hex)
    {
        var path = Path.Combine(objectsDirectory, hex[..2], hex[2..]);
        FileStream file;
        try
        {
            // bufferSize 1 disables FileStream's buffer; ZLibStream reads in large chunks itself.
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }

        using (file)
        using (var zlib = new ZLibStream(file, CompressionMode.Decompress))
        {
            var (type, size) = ReadHeader(zlib, path);
            var content = new byte[size];
            try
            {
                zlib.ReadExactly(content);
            }
            catch (EndOfStreamException exception)
            {
                throw new InvalidDataException($"Loose object '{path}' is shorter than its header says.", exception);
            }
            if (zlib.ReadByte() != -1)
                throw new InvalidDataException($"Loose object '{path}' is longer than its header says.");
            return new GitObject(type, content);
        }
    }

    private static (GitObjectType Type, int Size) ReadHeader(Stream zlib, string path)
    {
        Span<byte> header = stackalloc byte[MaxHeaderLength];
        var length = 0;
        while (true)
        {
            var next = zlib.ReadByte();
            if (next < 0 || length == MaxHeaderLength)
                throw new InvalidDataException($"Loose object '{path}' has no valid header.");
            if (next == 0)
                break;
            header[length++] = (byte)next;
        }

        var text = Encoding.ASCII.GetString(header[..length]);
        var space = text.IndexOf(' ');
        if (space <= 0 || !int.TryParse(text.AsSpan(space + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var size))
            throw new InvalidDataException($"Loose object '{path}' has a malformed header '{text}'.");
        if (size > Array.MaxLength)
            throw new InvalidDataException($"Loose object '{path}' declares {size} bytes, more than an array can hold.");

        GitObjectType type = text[..space] switch
        {
            "commit" => GitObjectType.Commit,
            "tree" => GitObjectType.Tree,
            "blob" => GitObjectType.Blob,
            "tag" => GitObjectType.Tag,
            _ => throw new InvalidDataException($"Loose object '{path}' has an unknown type '{text[..space]}'."),
        };
        return (type, size);
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.LooseObjectReaderTests`
Expected: PASS, 9 tests (3 facts, 6 theory rows).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Objects/LooseObjectReader.cs tests/Darkraise.Tests/Git/LooseObjectReaderTests.cs
git add src/Darkraise/Git/Objects/LooseObjectReader.cs tests/Darkraise.Tests/Git/LooseObjectReaderTests.cs
git commit -m "feat(git): read loose objects"
```

---

### Task 6: Object database and read session

**Files:**
- Create: `src/Darkraise/Git/Objects/ObjectDatabase.cs`
- Create: `src/Darkraise/Git/Objects/ObjectReadSession.cs`
- Test: `tests/Darkraise.Tests/Git/ObjectReadSessionTests.cs`

**Interfaces:**
- Consumes: `ObjectDirectories` (Task 1); `GitObject`, `ObjectId`, `CatFileOracle` (Task 4); `LooseObjectReader` (Task 5); `RepositoryLayout`, `ObjectFormat` (F0 Task 7)
- Produces: `ObjectDatabase`, `ObjectReadSession` (Contracts) — the public API plan F2 consumes

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

This task ships the public API reading loose objects only, with every returned object checked by `ObjectId.Verify`. Task 10 rewrites `ObjectReadSession.cs` to add packs; the tests written here must keep passing then.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/ObjectReadSessionTests.cs`:

```csharp
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class ObjectReadSessionTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<string> LooseRepositoryAsync(string name = "repo")
    {
        var repository = await _environment.InitRepositoryAsync(name);
        await _environment.CommitFileAsync(repository, "src/app/main.txt", "first", "one");
        await _environment.CommitFileAsync(repository, "src/app/main.txt", "second", "two");
        await _environment.GitAsync(repository, "tag", "-a", "v1", "-m", "release one");
        return repository;
    }

    private async Task<ObjectDatabase> OpenAsync(string repository) =>
        ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));

    [Fact]
    public async Task Every_loose_object_matches_git()
    {
        var repository = await LooseRepositoryAsync();
        using var session = (await OpenAsync(repository)).OpenSession();

        var count = await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );

        Assert.Equal(11, count);
    }

    [Fact]
    public async Task Object_ids_are_accepted_in_upper_case()
    {
        var repository = await LooseRepositoryAsync();
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.True(session.TryRead(head.ToUpperInvariant(), out var commit));
        Assert.Equal(GitObjectType.Commit, commit.Type);
    }

    [Fact]
    public async Task A_missing_object_returns_false()
    {
        var repository = await LooseRepositoryAsync();
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.False(session.TryRead(new string('0', 40), out var missing));
        Assert.Null(missing);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("zz00000000000000000000000000000000000000")]
    public async Task A_malformed_object_id_is_an_argument_error(string sha)
    {
        var repository = await LooseRepositoryAsync();
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.Throws<ArgumentException>(() => session.TryRead(sha, out _));
    }

    [Fact]
    public async Task Objects_in_an_alternate_are_found()
    {
        var source = await LooseRepositoryAsync("source");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--shared", source, clone);
        await _environment.CommitFileAsync(clone, "clone.txt", "only in the clone", "clone commit");
        using var session = (await OpenAsync(clone)).OpenSession();

        var count = await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            clone,
            sha => session.TryRead(sha, out var found) ? found : null
        );

        // 11 objects from the source plus the clone's commit, root tree and blob.
        Assert.Equal(14, count);
    }

    [Fact]
    public async Task A_loose_object_whose_content_does_not_match_its_id_is_invalid_data()
    {
        var repository = await LooseRepositoryAsync();
        var blob = await _environment.GitAsync(repository, "rev-parse", "HEAD:src/app/main.txt");
        var path = Path.Combine(repository, ".git", "objects", blob[..2], blob[2..]);
        File.SetAttributes(path, FileAttributes.Normal);
        using (var output = new FileStream(path, FileMode.Create))
        using (var zlib = new System.IO.Compression.ZLibStream(output, System.IO.Compression.CompressionLevel.Optimal))
            zlib.Write("blob 6\0SECOND"u8);
        using var session = (await OpenAsync(repository)).OpenSession();

        // The file inflates cleanly to a well-formed blob, but not to the blob this id names.
        Assert.Throws<InvalidDataException>(() => session.TryRead(blob, out _));
    }

    [Fact]
    public async Task A_disposed_session_refuses_reads()
    {
        var repository = await LooseRepositoryAsync();
        var session = (await OpenAsync(repository)).OpenSession();

        session.Dispose();
        session.Dispose();

        Assert.Throws<ObjectDisposedException>(() => session.TryRead(new string('0', 40), out _));
    }

    [Fact]
    public async Task Opening_a_sha256_repository_is_not_supported()
    {
        var repository = await _environment.InitRepositoryAsync("sha256", "--object-format=sha256");
        var layout = await CatFileOracle.LayoutAsync(_environment, repository);

        Assert.Throws<NotSupportedException>(() => ObjectDatabase.Open(layout));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.ObjectReadSessionTests`
Expected: build fails with CS0103/CS0246 (`ObjectDatabase` could not be found).

- [ ] **Step 3: Write the database**

Create `src/Darkraise/Git/Objects/ObjectDatabase.cs`:

```csharp
using Darkraise.Git.Layout;

namespace Darkraise.Git.Objects;

public sealed class ObjectDatabase
{
    private ObjectDatabase(IReadOnlyList<string> directories)
    {
        Directories = directories;
    }

    // The repository's own objects directory first, then its alternates in git's discovery order.
    internal IReadOnlyList<string> Directories { get; }

    public static ObjectDatabase Open(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.ObjectFormat != ObjectFormat.Sha1)
            throw new NotSupportedException("The managed object reader supports SHA-1 repositories only.");

        return new ObjectDatabase(ObjectDirectories.Resolve(Path.Combine(layout.CommonDir, "objects")));
    }

    public ObjectReadSession OpenSession() => new(this);
}
```

- [ ] **Step 4: Write the session**

Create `src/Darkraise/Git/Objects/ObjectReadSession.cs`:

```csharp
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Git.Objects;

// Not thread-safe: one session serves one query batch on one thread.
public sealed class ObjectReadSession : IDisposable
{
    private readonly ObjectDatabase _database;
    private bool _disposed;

    internal ObjectReadSession(ObjectDatabase database)
    {
        _database = database;
    }

    public bool TryRead(string sha, [NotNullWhen(true)] out GitObject? obj)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var id = ObjectId.Parse(sha);

        obj = ReadLoose(id);
        if (obj is null)
            return false;

        ObjectId.Verify(id, obj.Type, obj.Content.Span);
        return true;
    }

    public void Dispose() => _disposed = true;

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
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.ObjectReadSessionTests`
Expected: PASS, 9 tests (7 facts, 2 theory rows).

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Objects/ObjectDatabase.cs src/Darkraise/Git/Objects/ObjectReadSession.cs tests/Darkraise.Tests/Git/ObjectReadSessionTests.cs
git add src/Darkraise/Git/Objects/ObjectDatabase.cs src/Darkraise/Git/Objects/ObjectReadSession.cs tests/Darkraise.Tests/Git/ObjectReadSessionTests.cs
git commit -m "feat(git): open read sessions on the object store"
```

---

### Task 7: Pack index reader

**Files:**
- Create: `src/Darkraise/Git/Objects/PackIndex.cs`
- Create: `tests/Darkraise.Tests/Git/ObjectFixtures.cs`
- Test: `tests/Darkraise.Tests/Git/PackIndexTests.cs`

**Interfaces:**
- Consumes: `ObjectId` (Task 4); `GitTestEnvironment` (F0 Task 6); `GitInvocation` (F0 Task 5)
- Produces: `PackIndex`, `ObjectFixtures` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

Pack index v2 layout: magic `FF 74 4F 63`, version 2 (big-endian), a 256-entry fan-out table (entry `b` = number of ids whose first byte is at most `b`), the sorted 20-byte ids, one CRC-32 per id, one 4-byte offset per id (high bit set: the low 31 bits index the 8-byte large-offset table that follows), then the pack's SHA-1 and the SHA-1 of every index byte before it. `Parse` verifies that checksum, the id order and the fanout buckets, so a damaged index is rejected before any lookup.

- [ ] **Step 1: Write the fixture helper**

Create `tests/Darkraise.Tests/Git/ObjectFixtures.cs`:

```csharp
using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

internal static class ObjectFixtures
{
    // One 200-line file rewritten once per revision with three random line edits, plus an annotated tag,
    // all in one pack.
    // Neighbouring versions differ by a few lines and distant ones by many, so a repack with a deep
    // --depth builds long delta chains instead of deltifying everything against the newest version.
    public static async Task<string> CreateEditedFileRepositoryAsync(
        GitTestEnvironment environment,
        string name,
        int revisions,
        int seed = 1
    )
    {
        var repository = await environment.InitRepositoryAsync(name);
        var random = new Random(seed);
        var lines = new string[200];
        for (var i = 0; i < lines.Length; i++)
            lines[i] = $"line {i}: {random.NextInt64():x16}";

        var script = new StringBuilder();
        for (var revision = 1; revision <= revisions; revision++)
        {
            for (var edit = 0; edit < 3; edit++)
                lines[random.Next(lines.Length)] = $"edit {revision}.{edit}: {random.NextInt64():x16}";
            var content = string.Join('\n', lines) + "\n";

            script.Append("commit refs/heads/main\n");
            script.Append(
                CultureInfo.InvariantCulture,
                $"committer Fixture <fixture@example.invalid> {1_700_000_000 + revision} +0000\n"
            );
            script.Append(CultureInfo.InvariantCulture, $"data <<EOF\nrevision {revision}\nEOF\n");
            script.Append("M 100644 inline big.txt\n");
            script.Append(CultureInfo.InvariantCulture, $"data {Encoding.UTF8.GetByteCount(content)}\n{content}\n");
        }
        script.Append("tag v1\nfrom refs/heads/main\n");
        script.Append("tagger Fixture <fixture@example.invalid> 1700000000 +0000\n");
        script.Append("data <<EOF\nrelease one\nEOF\n");

        // fast-import explodes imports under fastimport.unpackLimit (100 objects) into loose objects; 0 keeps
        // every fixture in a single pack whatever its size.
        var import = await environment.Runner.RunAsync(
            new GitInvocation(repository, ["-c", "fastimport.unpackLimit=0", "fast-import", "--quiet"])
            {
                IsRead = false,
                StandardInput = Encoding.UTF8.GetBytes(script.ToString()),
            }
        );
        Assert.True(import.Success, import.StandardError);
        await environment.GitAsync(repository, "reset", "-q", "--hard", "main");
        return repository;
    }

    public static string PackDirectory(string repository) => Path.Combine(repository, ".git", "objects", "pack");

    public static IReadOnlyList<string> IndexPaths(string repository) =>
        Directory.GetFiles(PackDirectory(repository), "*.idx").Order(StringComparer.Ordinal).ToArray();

    // The deepest "chain length = N" line that git verify-pack -v prints; 0 when the pack has no deltas.
    public static async Task<int> MaxChainLengthAsync(GitTestEnvironment environment, string repository, string indexPath)
    {
        var output = await environment.GitAsync(repository, "verify-pack", "-v", indexPath);
        var deepest = 0;
        foreach (var line in output.Split('\n'))
        {
            if (!line.StartsWith("chain length = ", StringComparison.Ordinal))
                continue;
            var colon = line.IndexOf(':');
            deepest = Math.Max(deepest, int.Parse(line["chain length = ".Length..colon], CultureInfo.InvariantCulture));
        }
        return deepest;
    }
}
```

- [ ] **Step 2: Write the failing test**

Create `tests/Darkraise.Tests/Git/PackIndexTests.cs`:

```csharp
using System.Globalization;
using System.Security.Cryptography;
using Darkraise.Git.Execution;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class PackIndexTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // git show-index prints "<offset> <sha> (<crc32>)" per entry, in index order.
    private async Task<List<(long Offset, string Sha, uint Crc)>> ShowIndexAsync(string repository, string indexPath)
    {
        var result = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["show-index"]) { StandardInput = await File.ReadAllBytesAsync(indexPath) }
        );
        Assert.True(result.Success, result.StandardError);
        return result
            .OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' '))
            .Select(parts =>
                (
                    long.Parse(parts[0], CultureInfo.InvariantCulture),
                    parts[1],
                    uint.Parse(parts[2].Trim('(', ')'), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                )
            )
            .ToList();
    }

    private static void AssertMatches(PackIndex index, List<(long Offset, string Sha, uint Crc)> expected)
    {
        Assert.Equal(expected.Count, index.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Sha, ObjectId.ToHex(index.Name(i)));
            Assert.Equal(expected[i].Offset, index.OffsetAt(i));
            Assert.Equal(expected[i].Crc, index.CrcAt(i));
            Assert.True(index.TryFindOffset(ObjectId.Parse(expected[i].Sha), out var offset));
            Assert.Equal(expected[i].Offset, offset);
        }
    }

    [Fact]
    public async Task A_repacked_index_matches_git_show_index()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 20);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));

        var index = PackIndex.Read(indexPath);

        AssertMatches(index, await ShowIndexAsync(repository, indexPath));
        Assert.Equal(0, index.LargeOffsetCount);
    }

    [Fact]
    public async Task Large_offsets_are_read_from_the_64_bit_table()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 20);
        // --index-version=2,512 forces every entry stored past byte 512 into the 64-bit table.
        await _environment.GitAsync(
            repository,
            "pack-objects",
            "-q",
            "--revs",
            "--all",
            "--index-version=2,512",
            Path.Combine(repository, ".git", "objects", "pack", "forced")
        );
        var indexPath = Assert.Single(Directory.GetFiles(ObjectFixtures.PackDirectory(repository), "forced-*.idx"));

        var index = PackIndex.Read(indexPath);

        AssertMatches(index, await ShowIndexAsync(repository, indexPath));
        Assert.InRange(index.LargeOffsetCount, 1, index.Count - 1);
    }

    [Fact]
    public async Task Ids_absent_from_the_index_are_not_found()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var index = PackIndex.Read(Assert.Single(ObjectFixtures.IndexPaths(repository)));
        var present = ObjectId.Parse(ObjectId.ToHex(index.Name(0)));
        present[^1] ^= 0xFF;

        Assert.False(index.TryFindOffset(new byte[20], out _));
        Assert.False(index.TryFindOffset(Enumerable.Repeat((byte)0xFF, 20).ToArray(), out _));
        Assert.False(index.TryFindOffset(present, out _));
    }

    [Fact]
    public async Task Malformed_indexes_are_invalid_data()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var valid = await File.ReadAllBytesAsync(Assert.Single(ObjectFixtures.IndexPaths(repository)));

        byte[] Mutate(Action<byte[]> change)
        {
            var copy = (byte[])valid.Clone();
            change(copy);
            return copy;
        }

        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(Mutate(d => d[0] = 0), "bad-magic"));
        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(Mutate(d => d[7] = 3), "version-3"));
        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(valid[..^1], "truncated"));
        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(Mutate(d => d[8 + 4 * 10 + 3] = 0xFF), "fanout"));
        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(valid[..100], "short"));
    }

    // Recomputes the trailing SHA-1 so a test can reach the checks behind the checksum.
    private static byte[] Rehash(byte[] index)
    {
        SHA1.HashData(index.AsSpan(0, index.Length - 20), index.AsSpan(index.Length - 20));
        return index;
    }

    [Fact]
    public async Task Tampered_indexes_are_invalid_data()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var valid = await File.ReadAllBytesAsync(Assert.Single(ObjectFixtures.IndexPaths(repository)));
        var count = PackIndex.Parse(valid, "valid").Count;
        var namesStart = 8 + 256 * 4;
        var offsetsStart = namesStart + count * 24;
        var lastName = namesStart + (count - 1) * 20;
        Assert.NotEqual(0xFF, valid[lastName]);

        byte[] Mutate(Action<byte[]> change)
        {
            var copy = (byte[])valid.Clone();
            change(copy);
            return copy;
        }

        // An edited offset or checksum byte fails the checksum.
        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(Mutate(d => d[offsetsStart + 3] ^= 0x01), "offset"));
        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(Mutate(d => d[^1] ^= 0x01), "checksum"));
        // With the checksum recomputed, swapped ids fail the ordering check.
        Assert.Throws<InvalidDataException>(() =>
            PackIndex.Parse(
                Rehash(
                    Mutate(d =>
                    {
                        var first = d.AsSpan(namesStart, 20).ToArray();
                        d.AsSpan(namesStart + 20, 20).CopyTo(d.AsSpan(namesStart, 20));
                        first.CopyTo(d.AsSpan(namesStart + 20, 20));
                    })
                ),
                "order"
            )
        );
        // Moving the largest id into the 0xFF bucket keeps the order but contradicts the fanout table.
        Assert.Throws<InvalidDataException>(() => PackIndex.Parse(Rehash(Mutate(d => d[lastName] = 0xFF)), "bucket"));
        Assert.Equal(count, PackIndex.Parse(Rehash(Mutate(_ => { })), "rehashed").Count);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 3: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.PackIndexTests`
Expected: build fails with CS0103/CS0246 (`PackIndex` could not be found).

- [ ] **Step 4: Write the implementation**

Create `src/Darkraise/Git/Objects/PackIndex.cs`:

```csharp
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Darkraise.Git.Objects;

internal sealed class PackIndex
{
    private const int FanoutOffset = 8;
    private const int NamesOffset = FanoutOffset + 256 * 4;
    private const int TrailerLength = 2 * ObjectId.Length;
    private static ReadOnlySpan<byte> Magic => [0xFF, 0x74, 0x4F, 0x63];

    private readonly byte[] _data;
    private readonly int _crcOffset;
    private readonly int _offsetsOffset;
    private readonly int _largeOffsetsOffset;
    private readonly int _largeOffsetCount;

    private PackIndex(byte[] data, int count, int largeOffsetCount)
    {
        _data = data;
        Count = count;
        _crcOffset = NamesOffset + count * ObjectId.Length;
        _offsetsOffset = _crcOffset + count * 4;
        _largeOffsetsOffset = _offsetsOffset + count * 4;
        _largeOffsetCount = largeOffsetCount;
    }

    public int Count { get; }

    public int LargeOffsetCount
    {
        get
        {
            var large = 0;
            for (var i = 0; i < Count; i++)
            {
                if ((RawOffset(i) & 0x8000_0000) != 0)
                    large++;
            }
            return large;
        }
    }

    public ReadOnlySpan<byte> PackChecksum => _data.AsSpan(_data.Length - TrailerLength, ObjectId.Length);

    public static PackIndex Read(string path)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 1
        );
        if (stream.Length > Array.MaxLength)
            throw new InvalidDataException($"Pack index '{path}' is too large.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return Parse(data, path);
    }

    public static PackIndex Parse(byte[] data, string path)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Length < NamesOffset + TrailerLength || !data.AsSpan(0, 4).SequenceEqual(Magic))
            throw new InvalidDataException($"'{path}' is not a version 2 pack index.");
        var version = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4));
        if (version != 2)
            throw new InvalidDataException($"Pack index '{path}' has unsupported version {version}.");

        uint previous = 0;
        for (var i = 0; i < 256; i++)
        {
            var value = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(FanoutOffset + i * 4));
            if (value < previous)
                throw new InvalidDataException($"Pack index '{path}' has a decreasing fanout table.");
            previous = value;
        }

        // Each object costs 20 bytes of name, 4 of CRC and 4 of offset; whatever is left before the trailer
        // must be whole 8-byte large offsets.
        var count = (long)previous;
        var fixedLength = NamesOffset + count * 28 + TrailerLength;
        if (fixedLength > data.Length || (data.Length - fixedLength) % 8 != 0)
            throw new InvalidDataException($"Pack index '{path}' has the wrong length for {count} objects.");

        // The last 20 bytes are the SHA-1 of everything before them.
        Span<byte> checksum = stackalloc byte[ObjectId.Length];
        SHA1.HashData(data.AsSpan(0, data.Length - ObjectId.Length), checksum);
        if (!checksum.SequenceEqual(data.AsSpan(data.Length - ObjectId.Length)))
            throw new InvalidDataException($"Pack index '{path}' fails its checksum.");

        var index = new PackIndex(data, (int)count, (int)((data.Length - fixedLength) / 8));
        for (var i = 0; i < index.Count; i++)
        {
            var name = index.Name(i);
            if (i > 0 && index.Name(i - 1).SequenceCompareTo(name) >= 0)
                throw new InvalidDataException($"Pack index '{path}' lists object ids out of order.");
            var bucketStart = name[0] == 0 ? 0 : index.Fanout(name[0] - 1);
            if (i < bucketStart || i >= index.Fanout(name[0]))
                throw new InvalidDataException($"Pack index '{path}' has a fanout table that disagrees with its ids.");

            var raw = index.RawOffset(i);
            if ((raw & 0x8000_0000) != 0 && (raw & 0x7FFF_FFFF) >= index._largeOffsetCount)
                throw new InvalidDataException($"Pack index '{path}' points past its large offset table.");
        }
        return index;
    }

    public bool TryFindOffset(ReadOnlySpan<byte> id, out long offset)
    {
        var first = id[0];
        var low = first == 0 ? 0 : (int)Fanout(first - 1);
        var high = (int)Fanout(first);
        while (low < high)
        {
            var middle = (low + high) >>> 1;
            var comparison = Name(middle).SequenceCompareTo(id);
            if (comparison == 0)
            {
                offset = OffsetAt(middle);
                return true;
            }
            if (comparison < 0)
                low = middle + 1;
            else
                high = middle;
        }

        offset = 0;
        return false;
    }

    public ReadOnlySpan<byte> Name(int index) => _data.AsSpan(NamesOffset + index * ObjectId.Length, ObjectId.Length);

    public uint CrcAt(int index) => BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_crcOffset + index * 4));

    public long OffsetAt(int index)
    {
        var raw = RawOffset(index);
        if ((raw & 0x8000_0000) == 0)
            return raw;

        var large = BinaryPrimitives.ReadUInt64BigEndian(_data.AsSpan(_largeOffsetsOffset + (int)(raw & 0x7FFF_FFFF) * 8));
        if (large > long.MaxValue)
            throw new InvalidDataException($"Pack offset {large} is out of range.");
        return (long)large;
    }

    private uint Fanout(int index) => BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(FanoutOffset + index * 4));

    private uint RawOffset(int index) => BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_offsetsOffset + index * 4));
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.PackIndexTests`
Expected: PASS, 5 tests. `Large_offsets_are_read_from_the_64_bit_table` proves both offset widths in one index: its `InRange` assertion needs at least one 31-bit and one 64-bit entry.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Objects/PackIndex.cs tests/Darkraise.Tests/Git/ObjectFixtures.cs tests/Darkraise.Tests/Git/PackIndexTests.cs
git add src/Darkraise/Git/Objects/PackIndex.cs tests/Darkraise.Tests/Git/ObjectFixtures.cs tests/Darkraise.Tests/Git/PackIndexTests.cs
git commit -m "feat(git): read pack index version 2"
```

---

### Task 8: Pack entry reader

**Files:**
- Create: `src/Darkraise/Git/Objects/PackFile.cs`
- Test: `tests/Darkraise.Tests/Git/PackFileTests.cs`

**Interfaces:**
- Consumes: `ObjectId`, `CatFileOracle` (Task 4); `PackIndex`, `ObjectFixtures` (Task 7); `GitTestEnvironment` (F0 Task 6)
- Produces: `PackEntryKind`, `PackEntryHeader`, `PackFile` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

Pack entry layout: the first byte holds a continuation bit (7), the type (bits 4-6) and the low 4 size bits; each continuation byte adds 7 more size bits, little-endian. An offset delta (type 6) follows with a big-endian base-128 distance where every continuation adds one before shifting (`distance = ((distance + 1) << 7) | next`), and the base sits at `entry offset - distance`. A reference delta (type 7) follows with the base's 20-byte id. The zlib stream comes next and inflates to exactly the header's size.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/PackFileTests.cs`:

```csharp
using System.Globalization;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class PackFileTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private sealed record VerifyPackRow(string Sha, string Type, long Size, long Offset, string? BaseSha);

    // git verify-pack -v rows: "<sha> <type> <size> <size-in-pack> <offset> [<depth> <base-sha>]".
    // For a delta, <type> is the resolved type and <size> is the delta's own size.
    private async Task<List<VerifyPackRow>> VerifyPackAsync(string repository, string indexPath)
    {
        var output = await _environment.GitAsync(repository, "verify-pack", "-v", indexPath);
        var rows = new List<VerifyPackRow>();
        foreach (var line in output.Split('\n'))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length is not (5 or 7) || parts[0].Length != 40)
                continue;
            rows.Add(
                new VerifyPackRow(
                    parts[0],
                    parts[1],
                    long.Parse(parts[2], CultureInfo.InvariantCulture),
                    long.Parse(parts[4], CultureInfo.InvariantCulture),
                    parts.Length == 7 ? parts[6] : null
                )
            );
        }
        return rows;
    }

    private async Task AssertEntriesMatchGitAsync(string repository, PackEntryKind expectedDeltaKind)
    {
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var rows = await VerifyPackAsync(repository, indexPath);
        var expected = await CatFileOracle.ReadAllAsync(_environment, repository);
        using var pack = PackFile.TryOpen(indexPath);
        Assert.NotNull(pack);
        var shaAtOffset = rows.ToDictionary(row => row.Offset, row => row.Sha);

        Assert.Equal(pack.Index.Count, rows.Count);
        var deltas = 0;
        foreach (var row in rows)
        {
            var header = pack.ReadHeader(row.Offset);
            Assert.Equal(row.Size, header.Size);
            if (row.BaseSha is null)
            {
                Assert.Equal(row.Type, header.Kind.ToString().ToLowerInvariant());
                Assert.Equal(expected[row.Sha].Content.ToArray(), pack.Inflate(header.DataOffset, header.Size));
                continue;
            }

            deltas++;
            Assert.Equal(expectedDeltaKind, header.Kind);
            var baseSha =
                header.Kind == PackEntryKind.OffsetDelta ? shaAtOffset[header.BaseOffset] : ObjectId.ToHex(header.BaseId);
            Assert.Equal(row.BaseSha, baseSha);
            Assert.Equal(row.Size, pack.Inflate(header.DataOffset, header.Size).Length);
        }
        Assert.True(deltas > 0, "the fixture pack has no deltas");
    }

    [Fact]
    public async Task Offset_delta_entries_match_git_verify_pack()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 30);
        await _environment.GitAsync(repository, "repack", "-adfq", "--depth=50", "--window=250");

        await AssertEntriesMatchGitAsync(repository, PackEntryKind.OffsetDelta);
    }

    [Fact]
    public async Task Reference_delta_entries_match_git_verify_pack()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 30);
        await _environment.GitAsync(
            repository,
            "-c",
            "repack.useDeltaBaseOffset=false",
            "repack",
            "-adfq",
            "--depth=50",
            "--window=250"
        );

        await AssertEntriesMatchGitAsync(repository, PackEntryKind.ReferenceDelta);
    }

    [Fact]
    public async Task An_index_without_its_pack_is_skipped()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 3);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var packPath = Path.ChangeExtension(indexPath, ".pack");
        File.SetAttributes(packPath, FileAttributes.Normal);
        File.Delete(packPath);

        Assert.Null(PackFile.TryOpen(indexPath));
        Assert.Null(PackFile.TryOpen(Path.Combine(ObjectFixtures.PackDirectory(repository), "pack-missing.idx")));
    }

    [Fact]
    public async Task The_open_pack_can_still_be_deleted_by_another_process()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 3);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var packPath = Path.ChangeExtension(indexPath, ".pack");
        using var pack = PackFile.TryOpen(indexPath);
        Assert.NotNull(pack);

        File.SetAttributes(packPath, FileAttributes.Normal);
        File.SetAttributes(indexPath, FileAttributes.Normal);
        File.Delete(packPath);
        File.Delete(indexPath);

        Assert.False(File.Exists(packPath));
        Assert.False(File.Exists(indexPath));
        Assert.Equal(PackEntryKind.Commit, pack.ReadHeader(12).Kind);
    }

    private async Task<(string IndexPath, string PackPath)> CopyPackAsync(string name)
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, name, revisions: 3);
        await _environment.GitAsync(repository, "repack", "-adfq");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var copyDirectory = _environment.CreateDirectory(name + "-copy");
        var indexCopy = Path.Combine(copyDirectory, Path.GetFileName(indexPath));
        var packCopy = Path.ChangeExtension(indexCopy, ".pack");
        File.Copy(indexPath, indexCopy);
        File.Copy(Path.ChangeExtension(indexPath, ".pack"), packCopy);
        File.SetAttributes(packCopy, FileAttributes.Normal);
        return (indexCopy, packCopy);
    }

    [Fact]
    public async Task A_pack_whose_trailer_differs_from_its_index_is_invalid_data()
    {
        var (indexPath, packPath) = await CopyPackAsync("repo");
        var bytes = await File.ReadAllBytesAsync(packPath);
        bytes[^1] ^= 0xFF;
        await File.WriteAllBytesAsync(packPath, bytes);

        Assert.Throws<InvalidDataException>(() => PackFile.TryOpen(indexPath));
    }

    [Fact]
    public async Task Damaged_entry_data_is_invalid_data()
    {
        var (indexPath, packPath) = await CopyPackAsync("repo");
        long dataOffset;
        long size;
        using (var intact = PackFile.TryOpen(indexPath)!)
        {
            var largest = Enumerable
                .Range(0, intact.Index.Count)
                .Select(i => intact.ReadHeader(intact.Index.OffsetAt(i)))
                .Where(header => !header.IsDelta)
                .MaxBy(header => header.Size);
            (dataOffset, size) = (largest.DataOffset, largest.Size);
        }
        var bytes = await File.ReadAllBytesAsync(packPath);
        for (var i = 4; i < 12; i++)
            bytes[dataOffset + i] ^= 0x5A;
        await File.WriteAllBytesAsync(packPath, bytes);
        using var damaged = PackFile.TryOpen(indexPath)!;

        Assert.Throws<InvalidDataException>(() => damaged.Inflate(dataOffset, size));
    }

    [Fact]
    public async Task Offsets_outside_the_pack_are_invalid_data()
    {
        var (indexPath, packPath) = await CopyPackAsync("repo");
        using var pack = PackFile.TryOpen(indexPath)!;

        Assert.Throws<InvalidDataException>(() => pack.ReadHeader(0));
        Assert.Throws<InvalidDataException>(() => pack.ReadHeader(new FileInfo(packPath).Length - 20));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.PackFileTests`
Expected: build fails with CS0103/CS0246 (`PackFile` / `PackEntryKind` could not be found).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Objects/PackFile.cs`:

```csharp
using System.Buffers.Binary;
using System.IO.Compression;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Git.Objects;

internal enum PackEntryKind
{
    Commit = 1,
    Tree = 2,
    Blob = 3,
    Tag = 4,
    OffsetDelta = 6,
    ReferenceDelta = 7,
}

internal readonly record struct PackEntryHeader(PackEntryKind Kind, long Size, long DataOffset, long BaseOffset, byte[]? BaseId)
{
    public bool IsDelta => Kind is PackEntryKind.OffsetDelta or PackEntryKind.ReferenceDelta;
}

internal sealed class PackFile : IDisposable
{
    private const int HeaderLength = 12;
    private const int MaxEntryHeaderLength = 32;
    private static ReadOnlySpan<byte> Signature => "PACK"u8;

    private readonly SafeFileHandle _handle;
    private readonly long _dataEnd;

    private PackFile(string packPath, PackIndex index, SafeFileHandle handle, long length)
    {
        PackPath = packPath;
        Index = index;
        _handle = handle;
        _dataEnd = length - ObjectId.Length;
    }

    public string PackPath { get; }

    public PackIndex Index { get; }

    // Returns null when the index or its pack disappeared, as happens when a repack replaces them.
    public static PackFile? TryOpen(string indexPath)
    {
        ArgumentNullException.ThrowIfNull(indexPath);

        var packPath = Path.ChangeExtension(indexPath, ".pack");
        PackIndex index;
        SafeFileHandle handle;
        try
        {
            index = PackIndex.Read(indexPath);
            // Sharing Delete lets git gc and repack delete or replace the pack while this handle is open.
            handle = File.OpenHandle(
                packPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                FileOptions.RandomAccess
            );
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }

        try
        {
            var length = RandomAccess.GetLength(handle);
            Validate(handle, length, index, packPath);
            return new PackFile(packPath, index, handle, length);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public bool TryFindOffset(ReadOnlySpan<byte> id, out long offset) => Index.TryFindOffset(id, out offset);

    public PackEntryHeader ReadHeader(long offset)
    {
        if (offset < HeaderLength || offset >= _dataEnd)
            throw new InvalidDataException($"Pack offset {offset} is outside '{PackPath}'.");

        Span<byte> buffer = stackalloc byte[MaxEntryHeaderLength];
        var available = RandomAccess.Read(_handle, buffer, offset);
        var bytes = buffer[..available];
        var position = 0;

        var current = Next(bytes, ref position);
        var kind = (PackEntryKind)((current >> 4) & 0x7);
        long size = current & 0x0F;
        var shift = 4;
        while ((current & 0x80) != 0)
        {
            current = Next(bytes, ref position);
            if (shift > 56)
                throw new InvalidDataException($"Entry at {offset} in '{PackPath}' has an oversized length.");
            size |= (long)(current & 0x7F) << shift;
            shift += 7;
        }

        long baseOffset = 0;
        byte[]? baseId = null;
        switch (kind)
        {
            case PackEntryKind.Commit or PackEntryKind.Tree or PackEntryKind.Blob or PackEntryKind.Tag:
                break;
            case PackEntryKind.OffsetDelta:
                current = Next(bytes, ref position);
                long distance = current & 0x7F;
                while ((current & 0x80) != 0)
                {
                    current = Next(bytes, ref position);
                    if (distance > (long.MaxValue >> 7) - 1)
                        throw new InvalidDataException($"Entry at {offset} in '{PackPath}' has an oversized base distance.");
                    distance = ((distance + 1) << 7) | (long)(current & 0x7F);
                }
                baseOffset = offset - distance;
                if (distance == 0 || baseOffset < HeaderLength)
                    throw new InvalidDataException($"Entry at {offset} in '{PackPath}' has an invalid base distance.");
                break;
            case PackEntryKind.ReferenceDelta:
                if (position + ObjectId.Length > bytes.Length)
                    throw new InvalidDataException($"Entry at {offset} in '{PackPath}' is truncated.");
                baseId = bytes.Slice(position, ObjectId.Length).ToArray();
                position += ObjectId.Length;
                break;
            default:
                throw new InvalidDataException($"Entry at {offset} in '{PackPath}' has invalid type {(int)kind}.");
        }

        return new PackEntryHeader(kind, size, offset + position, baseOffset, baseId);

        byte Next(ReadOnlySpan<byte> data, ref int index)
        {
            if (index >= data.Length)
                throw new InvalidDataException($"Entry at {offset} in '{PackPath}' is truncated.");
            return data[index++];
        }
    }

    public byte[] Inflate(long dataOffset, long size)
    {
        if (size > Array.MaxLength)
            throw new InvalidDataException($"Entry of {size} bytes in '{PackPath}' is too large.");

        var result = new byte[size];
        using var source = new PositionedReadStream(_handle, dataOffset, _dataEnd);
        using var zlib = new ZLibStream(source, CompressionMode.Decompress);
        try
        {
            zlib.ReadExactly(result);
        }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException($"Entry data at {dataOffset} in '{PackPath}' is truncated.", exception);
        }
        if (zlib.ReadByte() != -1)
            throw new InvalidDataException($"Entry data at {dataOffset} in '{PackPath}' is longer than its header says.");
        return result;
    }

    public void Dispose() => _handle.Dispose();

    private static void Validate(SafeFileHandle handle, long length, PackIndex index, string packPath)
    {
        Span<byte> header = stackalloc byte[HeaderLength];
        if (length < HeaderLength + ObjectId.Length || RandomAccess.Read(handle, header, 0) != HeaderLength)
            throw new InvalidDataException($"'{packPath}' is too short to be a pack.");
        if (!header[..4].SequenceEqual(Signature))
            throw new InvalidDataException($"'{packPath}' is not a pack file.");

        var version = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
        if (version is not (2 or 3))
            throw new InvalidDataException($"Pack '{packPath}' has unsupported version {version}.");
        var count = BinaryPrimitives.ReadUInt32BigEndian(header[8..]);
        if (count != (uint)index.Count)
            throw new InvalidDataException($"Pack '{packPath}' holds {count} objects but its index lists {index.Count}.");

        Span<byte> trailer = stackalloc byte[ObjectId.Length];
        if (RandomAccess.Read(handle, trailer, length - ObjectId.Length) != ObjectId.Length)
            throw new InvalidDataException($"Pack '{packPath}' is truncated.");
        if (!trailer.SequenceEqual(index.PackChecksum))
            throw new InvalidDataException($"Pack '{packPath}' does not match its index.");
    }

    // Reads through the handle at explicit offsets, so concurrent entries never share a file position.
    private sealed class PositionedReadStream(SafeFileHandle handle, long position, long end) : Stream
    {
        private long _position = position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var remaining = end - _position;
            if (remaining <= 0)
                return 0;
            if (buffer.Length > remaining)
                buffer = buffer[..(int)remaining];
            var read = RandomAccess.Read(handle, buffer, _position);
            _position += read;
            return read;
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.PackFileTests`
Expected: PASS, 7 tests. `The_open_pack_can_still_be_deleted_by_another_process` fails if the pack handle loses `FileShare.Delete` (checked by mutation on 2026-10-05).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Objects/PackFile.cs tests/Darkraise.Tests/Git/PackFileTests.cs
git add src/Darkraise/Git/Objects/PackFile.cs tests/Darkraise.Tests/Git/PackFileTests.cs
git commit -m "feat(git): read pack entries through shared handles"
```

---

### Task 9: Delta base cache

**Files:**
- Create: `src/Darkraise/Git/Objects/DeltaBaseCache.cs`
- Test: `tests/Darkraise.Tests/Git/DeltaBaseCacheTests.cs`

**Interfaces:**
- Consumes: `GitObjectType` (Task 4); `ObjectFixtures` (Task 7); `PackFile` (Task 8); `GitTestEnvironment` (F0 Task 6)
- Produces: `DeltaBaseCache` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/DeltaBaseCacheTests.cs`:

```csharp
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class DeltaBaseCacheTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // The cache keys on PackFile instances, so the tests open real packs.
    private async Task<string> IndexPathAsync()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 2);
        await _environment.GitAsync(repository, "repack", "-adfq");
        return Assert.Single(ObjectFixtures.IndexPaths(repository));
    }

    private static byte[] Payload(byte seed, int length) => Enumerable.Range(0, length).Select(i => (byte)(seed + i)).ToArray();

    [Fact]
    public async Task The_least_recently_used_entry_is_evicted_first()
    {
        using var pack = PackFile.TryOpen(await IndexPathAsync())!;
        var cache = new DeltaBaseCache(limit: 30);
        cache.Add(pack, 100, GitObjectType.Blob, Payload(1, 10));
        cache.Add(pack, 200, GitObjectType.Blob, Payload(2, 10));
        cache.Add(pack, 300, GitObjectType.Commit, Payload(3, 10));
        Assert.True(cache.TryGet(pack, 100, out _, out _));

        cache.Add(pack, 400, GitObjectType.Tree, Payload(4, 10));

        Assert.False(cache.TryGet(pack, 200, out _, out _));
        Assert.True(cache.TryGet(pack, 100, out var firstType, out var first));
        Assert.Equal(GitObjectType.Blob, firstType);
        Assert.Equal(Payload(1, 10), first);
        Assert.True(cache.TryGet(pack, 300, out var thirdType, out var third));
        Assert.Equal(GitObjectType.Commit, thirdType);
        Assert.Equal(Payload(3, 10), third);
        Assert.True(cache.TryGet(pack, 400, out var fourthType, out var fourth));
        Assert.Equal(GitObjectType.Tree, fourthType);
        Assert.Equal(Payload(4, 10), fourth);
        Assert.Equal(30, cache.Size);
        Assert.Equal(3, cache.Count);
    }

    [Fact]
    public async Task The_same_offset_in_two_packs_is_two_entries()
    {
        var indexPath = await IndexPathAsync();
        using var first = PackFile.TryOpen(indexPath)!;
        using var second = PackFile.TryOpen(indexPath)!;
        var cache = new DeltaBaseCache(limit: 100);

        cache.Add(first, 100, GitObjectType.Blob, Payload(10, 5));
        cache.Add(second, 100, GitObjectType.Tag, Payload(20, 5));

        Assert.True(cache.TryGet(first, 100, out var firstType, out var firstData));
        Assert.True(cache.TryGet(second, 100, out var secondType, out var secondData));
        Assert.Equal(GitObjectType.Blob, firstType);
        Assert.Equal(Payload(10, 5), firstData);
        Assert.Equal(GitObjectType.Tag, secondType);
        Assert.Equal(Payload(20, 5), secondData);
    }

    [Fact]
    public async Task An_entry_larger_than_the_limit_is_not_cached()
    {
        using var pack = PackFile.TryOpen(await IndexPathAsync())!;
        var cache = new DeltaBaseCache(limit: 8);

        cache.Add(pack, 100, GitObjectType.Blob, Payload(1, 9));

        Assert.False(cache.TryGet(pack, 100, out _, out _));
        Assert.Equal(0, cache.Size);
    }

    [Fact]
    public async Task Clear_empties_the_cache()
    {
        using var pack = PackFile.TryOpen(await IndexPathAsync())!;
        var cache = new DeltaBaseCache(limit: 100);
        cache.Add(pack, 100, GitObjectType.Blob, Payload(1, 10));

        cache.Clear();

        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.Size);
        Assert.False(cache.TryGet(pack, 100, out _, out _));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.DeltaBaseCacheTests`
Expected: build fails with CS0246 (`DeltaBaseCache` could not be found).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Objects/DeltaBaseCache.cs`:

```csharp
namespace Darkraise.Git.Objects;

// Least-recently-used cache of resolved pack entries, bounded by the total bytes it holds.
internal sealed class DeltaBaseCache(long limit)
{
    private readonly Dictionary<(PackFile Pack, long Offset), LinkedListNode<Entry>> _entries = [];
    private readonly LinkedList<Entry> _order = new();

    public long Limit { get; } = limit;

    public long Size { get; private set; }

    public int Count => _entries.Count;

    public bool TryGet(PackFile pack, long offset, out GitObjectType type, out byte[] data)
    {
        if (_entries.TryGetValue((pack, offset), out var node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
            type = node.Value.Type;
            data = node.Value.Data;
            return true;
        }

        type = default;
        data = [];
        return false;
    }

    public void Add(PackFile pack, long offset, GitObjectType type, byte[] data)
    {
        if (data.Length > Limit || _entries.ContainsKey((pack, offset)))
            return;

        _entries[(pack, offset)] = _order.AddFirst(new Entry(pack, offset, type, data));
        Size += data.Length;
        while (Size > Limit)
        {
            var oldest = _order.Last!;
            _order.RemoveLast();
            _entries.Remove((oldest.Value.Pack, oldest.Value.Offset));
            Size -= oldest.Value.Data.Length;
        }
    }

    public void Clear()
    {
        _entries.Clear();
        _order.Clear();
        Size = 0;
    }

    private sealed record Entry(PackFile Pack, long Offset, GitObjectType Type, byte[] Data);
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.DeltaBaseCacheTests`
Expected: PASS, 4 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Objects/DeltaBaseCache.cs tests/Darkraise.Tests/Git/DeltaBaseCacheTests.cs
git add src/Darkraise/Git/Objects/DeltaBaseCache.cs tests/Darkraise.Tests/Git/DeltaBaseCacheTests.cs
git commit -m "feat(git): cache resolved delta bases"
```

---

### Task 10: Packed reads in the session

**Files:**
- Modify: `src/Darkraise/Git/Objects/ObjectDatabase.cs` (the `OpenSession` line written in Task 6)
- Modify: `src/Darkraise/Git/Objects/ObjectReadSession.cs` (whole file replaced)
- Test: `tests/Darkraise.Tests/Git/PackedObjectReadTests.cs`

**Interfaces:**
- Consumes: `DeltaApplier` (Task 3); `GitObject`, `ObjectId`, `CatFileOracle` (Task 4); `LooseObjectReader` (Task 5); `ObjectDatabase`, `ObjectReadSession`, `ObjectReadSessionTests` (Task 6); `PackIndex`, `ObjectFixtures` (Task 7); `PackFile`, `PackEntryHeader`, `PackEntryKind` (Task 8); `DeltaBaseCache` (Task 9)
- Produces: `ObjectDatabase.DefaultDeltaBaseCacheLimit`, `ObjectDatabase.OpenSession(long)`, `ObjectReadSession.Cache`, `ObjectReadSession.Packs`, `ObjectReadSession.MaxDeltaChainLength` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

Delta resolution is iterative, so a 4,095-deep chain (git's maximum) cannot overflow the stack: walk from the requested entry towards its base, pushing each delta, until a cached entry, a non-delta entry, or a loose reference-delta base is reached; then pop and apply the deltas, caching every intermediate result. Reference-delta bases are looked up in every pack (the base of a fixed thin pack sits after its delta) and then in loose files. `TryRead` then runs `ObjectId.Verify` on the result, which is what turns tampered type bits, a wrong base or an index pointing at another object into `InvalidDataException` instead of wrong bytes.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/PackedObjectReadTests.cs`:

```csharp
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class PackedObjectReadTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<ObjectDatabase> OpenAsync(string repository) =>
        ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));

    private static int CountEntries(ObjectReadSession session, Func<PackFile, PackEntryHeader, bool> predicate) =>
        session
            .Packs.SelectMany(pack =>
                Enumerable.Range(0, pack.Index.Count).Select(i => (pack, pack.ReadHeader(pack.Index.OffsetAt(i))))
            )
            .Count(entry => predicate(entry.pack, entry.Item2));

    [Fact]
    public async Task Deep_offset_delta_chains_match_git()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 120);
        await _environment.GitAsync(repository, "repack", "-adfq", "--depth=50", "--window=250");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        Assert.True(await ObjectFixtures.MaxChainLengthAsync(_environment, repository, indexPath) >= 30);
        using var session = (await OpenAsync(repository)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );

        Assert.True(CountEntries(session, (_, header) => header.Kind == PackEntryKind.OffsetDelta) > 100);
        Assert.InRange(session.Cache.Size, 1, session.Cache.Limit);
    }

    [Fact]
    public async Task Reference_delta_chains_match_git()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 120);
        await _environment.GitAsync(
            repository,
            "-c",
            "repack.useDeltaBaseOffset=false",
            "repack",
            "-adfq",
            "--depth=50",
            "--window=250"
        );
        using var session = (await OpenAsync(repository)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );

        Assert.True(CountEntries(session, (_, header) => header.Kind == PackEntryKind.ReferenceDelta) > 100);
        Assert.Equal(0, CountEntries(session, (_, header) => header.Kind == PackEntryKind.OffsetDelta));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(16L * 1024)]
    public async Task Small_delta_base_caches_still_resolve_every_chain(long cacheLimit)
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 120);
        await _environment.GitAsync(repository, "repack", "-adfq", "--depth=50", "--window=250");
        using var session = (await OpenAsync(repository)).OpenSession(cacheLimit);

        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );

        Assert.InRange(session.Cache.Size, 0, cacheLimit);
    }

    [Fact]
    public async Task A_fetched_thin_pack_resolves_bases_stored_after_their_deltas()
    {
        var source = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "source", revisions: 40);
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--no-local", source, clone);
        for (var i = 0; i < 5; i++)
            await _environment.CommitFileAsync(
                source,
                "big.txt",
                $"{i}\n" + await File.ReadAllTextAsync(Path.Combine(source, "big.txt")),
                $"later {i}"
            );
        // unpackLimit 1 keeps the fetched pack instead of exploding it; index-pack --fix-thin appends the
        // missing bases at its end, so their reference deltas point forward.
        await _environment.GitAsync(clone, "-c", "fetch.unpackLimit=1", "fetch", "-q", "origin");
        Assert.Equal(2, ObjectFixtures.IndexPaths(clone).Count);
        using var session = (await OpenAsync(clone)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(_environment, clone, sha => session.TryRead(sha, out var found) ? found : null);

        Assert.True(
            CountEntries(
                session,
                (pack, header) =>
                    header.Kind == PackEntryKind.ReferenceDelta
                    && pack.TryFindOffset(header.BaseId, out var baseOffset)
                    && baseOffset > header.DataOffset
            ) > 0
        );
    }

    [Fact]
    public async Task Large_index_offsets_resolve()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 30);
        var packDirectory = ObjectFixtures.PackDirectory(repository);
        foreach (var file in Directory.GetFiles(packDirectory))
            File.SetAttributes(file, FileAttributes.Normal);
        await _environment.GitAsync(
            repository,
            "pack-objects",
            "-q",
            "--revs",
            "--all",
            "--index-version=2,512",
            Path.Combine(packDirectory, "forced")
        );
        foreach (var file in Directory.GetFiles(packDirectory).Where(f => !Path.GetFileName(f).StartsWith("forced-")))
            File.Delete(file);
        using var session = (await OpenAsync(repository)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );

        var pack = Assert.Single(session.Packs);
        Assert.True(pack.Index.LargeOffsetCount > 0);
    }

    [Fact]
    public async Task Objects_are_found_in_every_pack_and_loose_alongside_a_multi_pack_index()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 20);
        await _environment.GitAsync(repository, "repack", "-adq");
        await _environment.CommitFileAsync(repository, "second.txt", "second pack", "second");
        await _environment.GitAsync(repository, "repack", "-dq");
        await _environment.GitAsync(repository, "multi-pack-index", "write");
        await _environment.CommitFileAsync(repository, "loose.txt", "still loose", "loose");
        Assert.True(File.Exists(Path.Combine(ObjectFixtures.PackDirectory(repository), "multi-pack-index")));
        using var session = (await OpenAsync(repository)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );

        Assert.Equal(2, session.Packs.Count);
    }

    [Fact]
    public async Task Packed_objects_in_an_alternate_are_found()
    {
        var source = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "source", revisions: 20);
        await _environment.GitAsync(source, "repack", "-adfq", "--depth=50", "--window=250");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--shared", source, clone);
        await _environment.CommitFileAsync(clone, "clone.txt", "clone only", "clone");
        using var session = (await OpenAsync(clone)).OpenSession();

        await CatFileOracle.AssertMatchesGitAsync(_environment, clone, sha => session.TryRead(sha, out var found) ? found : null);
    }

    [Fact]
    public async Task A_missing_object_returns_false_when_packs_exist()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.False(session.TryRead("ff" + new string('e', 38), out var missing));
        Assert.Null(missing);
    }

    // git writes packs read-only; the tamper tests edit a copy of the bytes and write it back.
    private static void Patch(string path, Action<byte[]> change)
    {
        File.SetAttributes(path, FileAttributes.Normal);
        var bytes = File.ReadAllBytes(path);
        change(bytes);
        File.WriteAllBytes(path, bytes);
    }

    // The first entry whose header satisfies the predicate, with its object id.
    private static (string Sha, PackEntryHeader Header, long Offset) FindEntry(
        string indexPath,
        Func<PackEntryHeader, bool> predicate
    )
    {
        using var pack = PackFile.TryOpen(indexPath)!;
        for (var i = 0; i < pack.Index.Count; i++)
        {
            var offset = pack.Index.OffsetAt(i);
            var header = pack.ReadHeader(offset);
            if (predicate(header))
                return (ObjectId.ToHex(pack.Index.Name(i)), header, offset);
        }
        throw new InvalidOperationException("No entry matched.");
    }

    [Fact]
    public async Task An_entry_whose_type_bits_were_changed_is_invalid_data()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var (sha, _, offset) = FindEntry(indexPath, header => header.Kind == PackEntryKind.Blob);
        // Bits 4-6 of the first header byte hold the type: turn the blob into a tree, keeping its size bits.
        Patch(Path.ChangeExtension(indexPath, ".pack"), bytes => bytes[offset] = (byte)((bytes[offset] & 0x8F) | (2 << 4)));
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.Throws<InvalidDataException>(() => session.TryRead(sha, out _));
    }

    [Fact]
    public async Task A_reference_delta_whose_base_id_was_changed_is_invalid_data()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        await _environment.GitAsync(repository, "-c", "repack.useDeltaBaseOffset=false", "repack", "-adfq");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var (sha, header, _) = FindEntry(indexPath, header => header.Kind == PackEntryKind.ReferenceDelta);
        // The 20-byte base id ends right where the compressed data starts.
        Patch(Path.ChangeExtension(indexPath, ".pack"), bytes => bytes[header.DataOffset - 1] ^= 0xFF);
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.Throws<InvalidDataException>(() => session.TryRead(sha, out _));
    }

    [Fact]
    public async Task An_index_pointing_an_id_at_another_object_is_invalid_data()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        string first;
        int count;
        using (var pack = PackFile.TryOpen(indexPath)!)
        {
            first = ObjectId.ToHex(pack.Index.Name(0));
            count = pack.Index.Count;
        }
        // Swap the 4-byte offsets of entries 0 and 1, then recompute the index checksum so it still opens.
        Patch(
            indexPath,
            bytes =>
            {
                var offsets = 8 + 256 * 4 + count * 24;
                var entry0 = bytes.AsSpan(offsets, 4).ToArray();
                bytes.AsSpan(offsets + 4, 4).CopyTo(bytes.AsSpan(offsets, 4));
                entry0.CopyTo(bytes.AsSpan(offsets + 4, 4));
                System.Security.Cryptography.SHA1.HashData(bytes.AsSpan(0, bytes.Length - 20), bytes.AsSpan(bytes.Length - 20));
            }
        );
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.Throws<InvalidDataException>(() => session.TryRead(first, out _));
    }

    [Fact]
    public async Task A_pack_that_reappears_is_found_by_the_same_session()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 5);
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var packPath = Path.ChangeExtension(indexPath, ".pack");
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        File.Move(packPath, packPath + ".away");
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.False(session.TryRead(head, out _));
        File.Move(packPath + ".away", packPath);

        Assert.True(session.TryRead(head, out var commit));
        Assert.Equal(GitObjectType.Commit, commit.Type);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.PackedObjectReadTests`
Expected: build fails with CS1061 (`ObjectReadSession` has no `Packs` / `Cache`) and CS1501 (no `OpenSession` overload takes 1 argument).

- [ ] **Step 3: Add the cache limit to the database**

In `src/Darkraise/Git/Objects/ObjectDatabase.cs`, replace this line:

```csharp
    public ObjectReadSession OpenSession() => new(this);
```

with:

```csharp
    internal const long DefaultDeltaBaseCacheLimit = 32L * 1024 * 1024;

    public ObjectReadSession OpenSession() => new(this, DefaultDeltaBaseCacheLimit);

    internal ObjectReadSession OpenSession(long deltaBaseCacheLimit) => new(this, deltaBaseCacheLimit);
```

- [ ] **Step 4: Replace the session**

Replace the whole content of `src/Darkraise/Git/Objects/ObjectReadSession.cs` with:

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
            LoadNewPacks();
            _packsLoaded = true;
        }

        obj = ReadFromPacks(id) ?? ReadLoose(id);
        // A repack since the last scan may have moved the object into a pack this session has not opened.
        if (obj is null && LoadNewPacks())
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
                if (_knownIndexes.Contains(indexPath))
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
}
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `tools/test.sh Darkraise.Tests.Git.PackedObjectReadTests`
Expected: PASS, 13 tests (11 facts, 2 theory rows).

Run: `tools/test.sh Darkraise.Tests.Git.ObjectReadSessionTests`
Expected: PASS, 9 tests (Task 6's tests, unchanged).

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Objects/ObjectDatabase.cs src/Darkraise/Git/Objects/ObjectReadSession.cs tests/Darkraise.Tests/Git/PackedObjectReadTests.cs
git add src/Darkraise/Git/Objects/ObjectDatabase.cs src/Darkraise/Git/Objects/ObjectReadSession.cs tests/Darkraise.Tests/Git/PackedObjectReadTests.cs
git commit -m "feat(git): resolve packed objects and deltas"
```

---

### Task 11: git gc while a session is open

**Files:**
- Test: `tests/Darkraise.Tests/Git/ObjectReadSessionGcTests.cs`

**Interfaces:**
- Consumes: `ObjectDatabase`, `ObjectReadSession` (Tasks 6 and 10); `CatFileOracle` (Task 4); `ObjectFixtures` (Task 7); `GitTestEnvironment` (F0 Task 6)
- Produces: nothing

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

This is spec section 7's file-handle test and the spec's Windows gc risk: `git gc` must be able to delete packs that an open session holds, and the session must still find an object that gc moved from a loose file into a new pack. The test adds no production code. If it fails, do not weaken it: report the failure, because it means the handle policy in `PackFile.TryOpen` or the rescan in `ObjectReadSession.TryRead` is broken.

- [ ] **Step 1: Write the test**

Create `tests/Darkraise.Tests/Git/ObjectReadSessionGcTests.cs`:

```csharp
using Darkraise.Git.Execution;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class ObjectReadSessionGcTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public async Task Git_gc_deletes_packs_a_session_holds_open()
    {
        // Two packs plus a loose commit, so gc has packs to delete and loose objects to pack.
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 20);
        await _environment.GitAsync(repository, "repack", "-adq");
        await _environment.CommitFileAsync(repository, "second.txt", "second pack", "second");
        await _environment.GitAsync(repository, "repack", "-dq");
        var looseSha = await _environment.CommitFileAsync(repository, "loose.txt", "still loose", "loose");
        var looseFile = Path.Combine(repository, ".git", "objects", looseSha[..2], looseSha[2..]);
        var oldPacks = ObjectFixtures.IndexPaths(repository).Select(path => Path.ChangeExtension(path, ".pack")).ToList();
        Assert.Equal(2, oldPacks.Count);
        Assert.True(File.Exists(looseFile));
        var database = ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));
        var inSecondPack = await _environment.GitAsync(repository, "rev-parse", "HEAD~1");
        var inFirstPack = await _environment.GitAsync(repository, "rev-parse", "HEAD~2");

        using var session = database.OpenSession();
        Assert.True(session.TryRead(inSecondPack, out _));
        Assert.True(session.TryRead(inFirstPack, out _));
        Assert.Equal(2, session.Packs.Count);

        // The token reaches the runner, which kills git's whole process tree if gc overruns.
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var gc = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["gc", "-q"]) { IsRead = false },
            deadline.Token
        );
        Assert.True(gc.Success, gc.StandardError);

        // Without FileShare.Delete gc still exits 0 but leaves the old packs behind, so assert they are gone.
        foreach (var pack in oldPacks)
            Assert.False(File.Exists(pack), $"{Path.GetFileName(pack)} survived gc");
        Assert.False(File.Exists(looseFile));
        Assert.True(session.TryRead(looseSha, out var moved));
        Assert.Equal(GitObjectType.Commit, moved.Type);

        using var fresh = database.OpenSession();
        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => fresh.TryRead(sha, out var found) ? found : null
        );
    }

    [Fact]
    public async Task Disposing_a_session_releases_every_pack_handle()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 10);
        await _environment.GitAsync(repository, "repack", "-adq");
        var database = ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));
        var session = database.OpenSession();
        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );
        var packPath = Path.ChangeExtension(Assert.Single(ObjectFixtures.IndexPaths(repository)), ".pack");

        session.Dispose();

        // FileShare.None succeeds only when no other handle to the file remains open.
        using var exclusive = new FileStream(packPath, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Empty(session.Packs);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test**

Run: `tools/test.sh Darkraise.Tests.Git.ObjectReadSessionGcTests`
Expected: PASS, 2 tests. On 2026-10-05 the gc test failed when packs were opened with `FileShare.Read` (the old packs survived gc) and when the rescan-on-miss was removed (the moved commit was not found), so a pass here is meaningful.

- [ ] **Step 3: Commit**

```bash
csharpier format tests/Darkraise.Tests/Git/ObjectReadSessionGcTests.cs
git add tests/Darkraise.Tests/Git/ObjectReadSessionGcTests.cs
git commit -m "test(git): prove gc can delete packs mid-session"
```

---

### Task 12: Documentation and final verification

**Files:**
- Modify: `CLAUDE.md` (the `### Git Utilities` section and the `## Namespace Conventions` paragraph, both as F0's Task 14 left them)

**Interfaces:**
- Consumes: the public API of Tasks 2, 4 and 6 (Contracts) for the example; the baseline log from Task 1
- Produces: nothing

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: Confirm F0's documentation text is present**

Run (Grep tool, or from Git Bash):

```bash
grep -n 'Namespaces: `Darkraise.Git.Execution`, `.Layout`, `.Refs`, `.Log`, `.Graph`. Reads set' CLAUDE.md
grep -n '`Git` (`.Execution`, `.Layout`, `.Refs`, `.Log`, `.Graph`),' CLAUDE.md
```

Expected: each prints one line. If either prints nothing, stop and report: F0's Task 14 text differs from what this task replaces.

- [ ] **Step 2: Document the object reader**

In `CLAUDE.md`, replace these three lines (written by F0's Task 14):

```markdown
Namespaces: `Darkraise.Git.Execution`, `.Layout`, `.Refs`, `.Log`, `.Graph`. Reads set `GIT_OPTIONAL_LOCKS=0`; pass
`IsRead = false` on a `GitInvocation` that writes. Tests use `GitRunnerOptions.Isolation` so they never read the
owner's git config.
```

with:

````markdown
Managed object reads start no git process. Fall back to the CLI when the check is not `None`, when `TryRead`
returns false, or when it throws `InvalidDataException` (corrupt or unsupported data). Dispose the session first:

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

Namespaces: `Darkraise.Git.Execution`, `.Layout`, `.Refs`, `.Log`, `.Graph`, `.Objects`. Reads set `GIT_OPTIONAL_LOCKS=0`;
pass `IsRead = false` on a `GitInvocation` that writes. Tests use `GitRunnerOptions.Isolation` so they never read the
owner's git config.
````

In the `## Namespace Conventions` paragraph, replace `` `Git` (`.Execution`, `.Layout`, `.Refs`, `.Log`, `.Graph`), `` with `` `Git` (`.Execution`, `.Layout`, `.Refs`, `.Log`, `.Graph`, `.Objects`), ``.

- [ ] **Step 3: Confirm no IL or AOT warnings were introduced**

Run: `tools/build.sh --warnings src/Darkraise/Darkraise.csproj`
Expected: build succeeds; no listed warning mentions a file under `src/Darkraise/Git/Objects/`.

- [ ] **Step 4: Run the Git tests**

Run: `tools/test.sh Darkraise.Tests.Git`
Expected: 0 failed. This plan adds 115 tests (12 + 31 + 15 + 8 + 9 + 9 + 5 + 7 + 4 + 13 + 2); with F0's 93 passed and 1 skipped that is 208 passed and 1 skipped. If F0's count on `master` differs, the total is F0's count plus 115.

- [ ] **Step 5: Run the full suite and compare with the baseline**

First run the suite as a background task and wait for its completion notification before going on:

```bash
tools/test.sh > .superpowers/sdd/2026-10-05-darkraise-git-objects-v0.1b/final-test.log 2>&1
```

Then confirm the run completed, and only then compare failures with the baseline:

```bash
W=.superpowers/sdd/2026-10-05-darkraise-git-objects-v0.1b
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
git commit -m "docs(git): document the managed object reader"
```
