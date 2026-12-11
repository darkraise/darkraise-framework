# Review record: 2026-12-06-data-base-exit

Plan: docs/dforge/plans/2026-12-06-data-base-exit.md
Retained: 2026-12-06

Review depth: full (spec,task-risk:1)
Acceptance QA: complete — 10 pass, 0 fail, 0 flaky, 9 cannot-test, 2 demo (QA tests 7acd7b9ca, ac3098c85; acceptance-report.md)
Final review: QA created no worktree here (the only qa-mutation worktree listed belongs to doment's 2026-12-03 plan, prunable, untouched); QA timer stopped. Next after compaction: step 2 external round (agy usable, codex off by setting), step 3 dedupe judge, then the one fix wave on: [lens:security] servers.py:674 pg_hba trust lines on the host cluster; [lens:silent-failures] servers.py:753 native-down exits 0 after a failed stop; [lens:silent-failures] Scenarios.cs:293 constraint accepts any DbUpdateException; judge-opus Minor: GIF a24 foreign register row (A20, before merge) and servers.py:779 native-down with pg_ctl missing; QA notes (not graded): native-up psql uses a connection string, not -h/-p/-U as spec words it
final review lens security — 0 Critical, 1 Important, 0 Minor; fixed 1, rejected 0
final review lens silent-failures — 0 Critical, 2 Important, 0 Minor; fixed 2, rejected 0
final review lens test-quality — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens code-quality — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0; parts -
Test ratio: 3217 test / 2949 code lines (3779eee..d0d7f15)
Final review: clean (commits 3779eee..d0d7f15, 2 parked)

## Amendments

## A1 — Task 2
Reason: spec §3.1 Wiring keeps the module's default logger so the output holds only the sample's lines, and the brief does not say so.
Cost if wrong: one extra clause.
### Old
````text
3. `Program`: parse C3's arguments (exit 2 before any container is built); `ServiceContainer` with `AddDbContext<CatalogueContext>(o => o.UsePostgres(connection, p => p.ManageDatabase()))`; run the scenarios in order, each in a new scope resolving a new context, with a `finally` that awaits `context.DisposeAsync()` before the scope's `Dispose()`; a `ScenarioFailure` exception type carries `expected` and `read` for the `FAIL <name>: <expected> / <read>` form; other exceptions print C3's exception form, adding `(SQLSTATE <code>)` for `DatabaseServerException`; after a failure skip to `cleanup`, keep exit 1. Never print the connection string or an exception's stack trace.
````
### New
````text
3. `Program`: parse C3's arguments (exit 2 before any container is built); `ServiceContainer` with `AddDbContext<CatalogueContext>(o => o.UsePostgres(connection, p => p.ManageDatabase()))` and no `ISimpleLoggerFactory` or `AddLogging` registration (spec §3.1: the module's default logger, so standard output holds only the sample's lines); run the scenarios in order, each in a new scope resolving a new context, with a `finally` that awaits `context.DisposeAsync()` before the scope's `Dispose()`; a `ScenarioFailure` exception type carries `expected` and `read` for the `FAIL <name>: <expected> / <read>` form; other exceptions print C3's exception form, adding `(SQLSTATE <code>)` for `DatabaseServerException`; after a failure skip to `cleanup`, keep exit 1. Never print the connection string or an exception's stack trace.
````

## A2 — Task 4
Reason: spec §3.5 names four workflow-pinning tool test files, and the commit stages two, so a pin fixed in the others would be left out of the pushed tree.
Cost if wrong: none; staging an unchanged file is a no-op.
### Old
````text
git add .github/workflows/portable-tests.yml .github/workflows/ci.yml tools/tests/test_data_base_exit.py tools/tests/test_workflows.py tools/tests/test_data_ci_services_acceptance.py
````
### New
````text
git add .github/workflows/portable-tests.yml .github/workflows/ci.yml tools/tests/test_data_base_exit.py tools/tests/test_workflows.py tools/tests/test_data_ci_services_acceptance.py tools/tests/test_data_aot_test_app_acceptance.py tools/tests/test_aot_matrix_acceptance.py
````

## A3 — Task 5
Reason: the expected message names the committed file while the line is deleted from a copy; only an edit of the committed inventory could produce it as written.
Cost if wrong: none; C4's message format is unchanged.
### Old
````text
- `tools/data/efcore-inventory::--check` (e2e): `dotnet run --project tools/data/efcore-inventory -- --check tools/data/efcore-inventory.txt` exits 0 after the file is written, and exits 1 with `inventory: tools/data/efcore-inventory.txt differs at line <n>` after one member line is deleted from a copy; fails today (no project).
````
### New
````text
- `tools/data/efcore-inventory::--check` (e2e): `dotnet run --project tools/data/efcore-inventory -- --check tools/data/efcore-inventory.txt` exits 0 after the file is written; `-- --check <copy>`, where `<copy>` is a scratch copy of the inventory with one member line deleted, exits 1 with `inventory: <copy> differs at line <n>`, and the committed file is never edited for this check; fails today (no project).
````

## A4 — Task 7
Reason: guard rule 4 needs a row for every public or protected Darkraise.Data member, and spec §3.2 item 4 opens `## Darkraise only` to any public member with no inventory counterpart, not driver members alone.
Cost if wrong: a `darkraise-only` row for a member a careful reader could map to EF Core; rule 2 still rejects one that duplicates a `supported` or `different` row.
### Old
````text
4. Part 4, `## Darkraise only`: the driver members the guide or sample names, `DatabaseServerException.SqlState` first (note: Npgsql's `PostgresException.SqlState`).
````
### New
````text
4. Part 4, `## Darkraise only`: `DatabaseServerException.SqlState` first (note: Npgsql's `PostgresException.SqlState`), then the other driver members the guide or sample names, then every public or protected member of `Darkraise.Data`, `Darkraise.Data.ChangeTracking` or `Darkraise.Data.Metadata.Builders` that rule 4 reports and that has no counterpart among the inventory's members (spec §3.2 item 4). A member that has an inventory counterpart is a `different` row under that counterpart's section, never a `darkraise-only` row.
````

## A5 — Header
Reason: `tools/ci-dispatch.sh` dispatches the checked-out branch's name unless `CI_DISPATCH_BRANCH` is set, and the run is on `auto/data-base-exit` while origin holds only `feat/data-base-exit`.
Cost if wrong: a redundant variable when the checkout is already `feat/data-base-exit`.
### Old
````text
- Pushes: `ALLOW_PUSH=1 git push origin feat/data-base-exit` only, at the end of Task 1 (and its fix commits), at the start of Task 9 (the benchmark dispatch, which also carries the sample's first CI runs) and in Task 10 (spec Decision 9); never `master`, never a tag. A push run superseded by a later push is cancelled (`gh run cancel <id>`) unless it is the run a gate reads.
````
### New
````text
- Pushes: `ALLOW_PUSH=1 git push origin feat/data-base-exit` only, at the end of Task 1 (and its fix commits), at the start of Task 9 (the benchmark dispatch, which also carries the sample's first CI runs) and in Task 10 (spec Decision 9); never `master`, never a tag. A push run superseded by a later push is cancelled (`gh run cancel <id>`) unless it is the run a gate reads.
- Dispatches: while the checked-out branch is not `feat/data-base-exit` (the auto run's `auto/data-base-exit`), every `tools/ci-dispatch.sh` call runs as `CI_DISPATCH_BRANCH=feat/data-base-exit tools/ci-dispatch.sh …` (otherwise the script dispatches the checked-out branch's name and exits 2 with "push it first"); that exit is never answered by pushing the local branch under its own name, and every `gh workflow run` takes `--ref feat/data-base-exit`.
````

## A6 — Task 2
Reason: `[MaxLength]` raises IL2026 under the project's `IsAotCompatible` and `TreatWarningsAsErrors`, which contradicts spec A1; under NativeAOT a length is best set fluently (§3.1).
Cost if wrong: one commit restores `[MaxLength]` with a suppression if the owner wants the annotation shown.
### Old
````text
2. `Book` (`long Id` identity key; `Isbn` with a unique index; `Title` and `Author` with `[Required]` and `[MaxLength]`; `DateOnly Published`; `decimal Price` with the fluent `HasColumnType("numeric(10,2)")` (the module has no `HasPrecision`, and EF Core's `[Precision]` is not reachable from a project that references `Darkraise` only); `Genre Genre` with `enum Genre { Fiction, History, Science }`, stored as text through the fluent `HasConversion<string>()`; `bool InStock`; `DateTimeOffset AddedAt`) and `Member` (`[Key] Guid Id` assigned by the client, configured `ValueGeneratedNever()`; `Name`; nullable `Email` with a unique index; `DateOnly JoinedOn`), annotations and the fluent API each for what it does best (§3.1). `CatalogueContext(DbContextOptions<CatalogueContext> options) : DbContext(options)` with `DbSet<Book> Books`, `DbSet<Member> Members` and `OnModelCreating` holding the fluent configuration (indexes, precision, table names).
````
### New
````text
2. `Book` (`long Id` identity key; `Isbn` with a unique index; `Title` and `Author` with `[Required]` and a length through the fluent `HasMaxLength` (200 and 120); `DateOnly Published`; `decimal Price` with the fluent `HasColumnType("numeric(10,2)")` (the module has no `HasPrecision`, and EF Core's `[Precision]` is not reachable from a project that references `Darkraise` only); `Genre Genre` with `enum Genre { Fiction, History, Science }`, stored as text through the fluent `HasConversion<string>()`; `bool InStock`; `DateTimeOffset AddedAt`) and `Member` (`[Key] Guid Id` assigned by the client, configured `ValueGeneratedNever()`; `[Required] Name` with `HasMaxLength(100)`; nullable `Email` with `HasMaxLength(200)` and a unique index; `DateOnly JoinedOn`), annotations and the fluent API each for what it does best (§3.1). No `[MaxLength]` anywhere in the sample and no IL2026 suppression: the .NET 10 BCL marks `MaxLengthAttribute`'s constructor `[RequiresUnreferencedCode]`, so under NativeAOT a length is set with `HasMaxLength`. `CatalogueContext(DbContextOptions<CatalogueContext> options) : DbContext(options)` with `DbSet<Book> Books`, `DbSet<Member> Members` and `OnModelCreating` holding the fluent configuration (indexes, lengths, precision, table names).
````

## A7 — Task 7
Reason: the guide and the module README must tell a NativeAOT reader that `[MaxLength]` raises IL2026 and that `HasMaxLength` is the form with no warning, as they already do for anonymous-type keys.
Cost if wrong: one sentence in each of two documents.
### Old
````text
1. Part 1, `## Moving an app`: every step of §3.2 item 1, the `OnConfiguring` before and after (context saving register row 9), the zero-warning constructor and record projection forms beside the IL2026 anonymous-type form (architecture decision 3, register row 8), and what replaces each Npgsql and Relational model extension the base offers.
````
### New
````text
1. Part 1, `## Moving an app`: every step of §3.2 item 1, the `OnConfiguring` before and after (context saving register row 9), the zero-warning constructor and record projection forms beside the IL2026 anonymous-type form (architecture decision 3, register row 8), a sentence in the NativeAOT step saying that `[MaxLength]` raises IL2026 at the attribute (the BCL marks its constructor `[RequiresUnreferencedCode]`) and that the fluent `HasMaxLength` is the zero-warning form the sample uses, and what replaces each Npgsql and Relational model extension the base offers. Add the same sentence to `src/Darkraise/Data/README.md` §Model's **NativeAOT** paragraph, after its anonymous-type `HasKey`/`HasIndex` sentence.
````

## A8 — Task 3
Reason: three acceptance guards from finished imaging epics fail on any new `.csproj`, but their specs promise only gate 2, and this plan must add projects under `samples/` (Task 2) and `tools/` (Task 5).
Cost if wrong: one commit restores the any-path clauses with `samples/` and `tools/` exempted.
### Old
````text
git commit -m "feat(samples): complete the data sample scenarios"
```
````
### New
````text
git commit -m "feat(samples): complete the data sample scenarios"
```

- [ ] **Step 6: Narrow the imaging "no project" guards to gate 2**

The JPEG A23, PNG/APNG A26 and GIF A27 statements read "The change adds no project (gate 2)". Gate 2 is `git ls-files 'src/*.csproj'` equal to `tools/gates/src-projects.txt`. Each guard keeps that check and loses only its any-path "added since a frozen base" clause, which would otherwise fail on this sample's project and on Task 5's `tools/data/efcore-inventory/EfCoreInventory.csproj`:
1. `tools/tests/test_jpeg_codec_acceptance.py::test_a23_the_change_adds_no_project`: delete the `base = run(["git", "merge-base", ...])`, `base_sha = ...`, `added = run([... "--diff-filter=A" ...])` and `self.assertEqual("", added.stdout.strip(), ...)` lines. Keep the `src/*.csproj` against `src-projects.txt` assertion. Delete the module constant `DISPATCH_BASE`, which is then unused.
2. `tests/Darkraise.Tests/Imaging/gif-codec-qa.acceptance.cs::a27_the_change_adds_no_project_to_src`: delete the `string? added = GitQa.TryRun("diff", "--name-only", "--diff-filter=A", ...)` statement and the `if (added is not null) Assert.Equal("", added.Trim());` that follows it. Keep the on-disk `src/` comparison and the `src-projects.txt`-at-base comparison.
3. `tests/Darkraise.Tests/Imaging/png-apng-qa.acceptance.cs::a26_the_change_adds_no_project`: replace the body with gif a27's first check. That is every `*.csproj` under `<root>/src` (skipping `/bin/` and `/obj/`), with relative paths using `/`, sorted ordinally, asserted equal to the non-empty lines of `tools/gates/src-projects.txt` sorted ordinally. Drop the whole-tree enumeration and the `QaRepo.Base` lookup in this method; `QaRepo.Base` stays because other tests use it.
Change nothing else in these files and add no new test.

Run: `timeout 600 python3 -m unittest tools.tests.test_jpeg_codec_acceptance.JpegCodecAcceptance.test_a23_the_change_adds_no_project -v` from the root (or `discover -s tools/tests -p 'test_jpeg_codec_acceptance.py'`), then `tools/test.sh --project core "FullyQualifiedName~GifCodecQaAcceptanceTests.a27|FullyQualifiedName~PngApngQaAcceptanceTests.a26" --exclude-trait Category=Corpus --timeout 900`.
Expected: PASS at this HEAD, where `samples/Darkraise.Data.Sample/Darkraise.Data.Sample.csproj` exists. Also run `git ls-files 'src/*.csproj' | LC_ALL=C sort | diff - tools/gates/src-projects.txt && echo "no new project"`, which prints `no new project`.

```bash
git add tools/tests/test_jpeg_codec_acceptance.py tests/Darkraise.Tests/Imaging/gif-codec-qa.acceptance.cs tests/Darkraise.Tests/Imaging/png-apng-qa.acceptance.cs
git commit -m "test(imaging): hold no-project guards to gate 2"
```
````
