# M2 merge-review residuals Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the six open M2 merge-review rows (31, 35, 36, 41, 42, 43) and the three adjacent defects the architecture critic found, each with a regression test seen to fail before its fix.

**Architecture:** Five independent slices of the portable core: the EPUB writer's media types, the EPUB meta form and cover precedence, the HTML tree builder's end of file, the job server's loops and its start lock, and two jobs tests that cannot fail. The job-server work is split so the loops move to the thread pool first and the start lock builds on them.

**Tech Stack:** .NET 10, C#, `Darkraise.Testing` (the `darkraise-core-tests` host, JIT and NativeAOT).

**Spec:** docs/dforge/specs/2026-12-12-m2-review-residuals-design.md

**Execution:** inline — `claude --model opus --effort high` — Task 5 totals 7 (start/stop concurrency, risk 3) and Task 4 totals 6 (risk 3)

**Parallelism:** sequential — inline execution

**Task check:** none — the task's own tests

**Integration check:** `timeout 3000 tools/test.sh --project core --exclude-trait Category=Corpus`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-improvement` on `feat/framework-m2-review-residuals`

**Plan review:** 2026-12-12 — dforge:judge-opus — executability 14 / coherence 17 / coverage 18 / assumptions 13 (round 1)

## Global Constraints

- Every change is in `src/Darkraise` (portable core: `Documents/Epub`, `Text/Html/Parsing`, `Jobs/Server`), `tests/Darkraise.Core.Tests`, `CHANGELOG.md` and `docs/dforge`. The only public API added is `EpubWriter.AddFile(string filename, byte[] content, string mediaType)`.
- Each regression test is run and seen to fail on the code before its fix. A statement a task calls a pin passes before and after. A test that cannot fail before its fix is reported in the task's ledger line, not kept silently.
- An existing test changes only where a task names it, or, in Task 3 only, where it pins the tree of an input that ends before the body (named in the ledger line); any other existing test that fails means the code is wrong.
- Tests go to `tests/Darkraise.Core.Tests`, beside the neighbouring test class named in each task, on `Darkraise.Testing` with the usings the neighbouring files have (never `using Xunit;`), so each runs under the JIT and in the NativeAOT host. Jobs tests drive time with `ManualClock` (`tests/Darkraise.Core.Tests/ManualClock.cs`) where the code reads the time provider; a wall-clock wait is used only where the spec or a task names one (a11's 200 ms, A11's 1 s bound, A12's 200 ms), because the job loops wait with `Task.Delay` on the wall clock. No new test carries `Category=Timing`.
- Internals are reachable from the core tests (`InternalsVisibleTo darkraise-core-tests`); a seam a task adds is `internal`.
- `Assert.Throws<T>` matches the exact type.
- `Darkraise` stays BCL-only with no native import, `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`: a change adds no warning (`tools/warnings.sh core`).
- Builds and test runs on this host run under the memory cap with an explicit timeout. `tools/test.sh` applies the cap itself; a filtered run is `timeout 1800 tools/test.sh --project core "FullyQualifiedName~<text>"` (alternatives joined with `|`, each starting `FullyQualifiedName~`). Any other `dotnet` command is wrapped as `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout <s> <command> -m:2 --disable-build-servers` (a linked worktree: no `dotnet build-server shutdown`). Never run two core suites at once (earlyoom ends both, exit 143).
- Each behaviour change gets its `CHANGELOG.md` line under `## [Unreleased]`, `### Changed`, in the task that makes it (spec §3.6).
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Comments: none by default; one only where the reason is not obvious from the code. Existing comments stay unless their code goes or they become wrong.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period, no attribution line. `docs/dforge` is git-ignored: its files are staged with `git add -f`. Run each git command as its own plain call.
- Pushes: none (`Early CI: none`); no merge (`Finish: keep`); no other worktree (`Worktree: in-place`). The run is unattended: a choice the spec does not settle goes up the ruling ladder and is recorded with `scripts/auto-run ruling add`. Kill only processes this session started; wait for long commands as background tasks.
- Windows Git Bash: a native program (`git.exe`, `jq.exe`) given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

Spec sections are cited as §n, acceptance statements as A<n>. `T` is `tests/Darkraise.Core.Tests`.

- **C1 Media-type overload** (Task 1). `public void AddFile(string filename, byte[] content, string mediaType)` on `EpubWriter`. Refusals: null `mediaType` → `ArgumentNullException` (param `mediaType`); malformed (empty, no `/` or more than one, an empty side, any whitespace, control character or `;`) → `ArgumentException` (param `mediaType`); `application/x-dtbncx+xml` (any ASCII case) or `EpubContentType.DtbookNcx` → `ArgumentException` (param `mediaType` or `type`) whose message contains `the writer generates the NCX`; `EpubContentType.Other` → `ArgumentException` (param `type`) whose message contains `AddFile(string, byte[], string)`; an undefined enum value → `ArgumentOutOfRangeException` (param `type`).
- **C2 Loop start** (Task 4, consumed by Task 5). `JobWorker.Start`, `ScheduledJobPoller.Start`, `RecurringJobScheduler.Start` and `MaintenanceTask.Start` keep their signatures and return before any of the loop's code runs; the loop runs on the thread pool, started through `Task.Run(..., CancellationToken.None)`.
- **C3 Start seam** (Task 5). `JobServer` gains `internal Action? StartingForTest`, invoked inside `lock (_stateGate)` after the registry read and the executor are built, immediately before `_starting = true` and the first field assignment.

## Assumptions (evidence)

- `_stateGate` is referenced only in `JobServer.cs` — `rg -n "_stateGate" src/Darkraise/Jobs/Server/*.cs`, 2026-12-12.
- Each loop's `Start` calls its `RunAsync` on the caller's thread today — `src/Darkraise/Jobs/Server/JobWorker.cs` `Start` assigns `_workerTask = RunAsync(...)`; `ScheduledJobPoller.Start`, `RecurringJobScheduler.Start` likewise; `MaintenanceTask.Start` assigns `Task.WhenAll(RunPurgeAsync(...), RunSweepAsync(...))` — read 2026-12-12.
- `HtmlTreeBuilder.Build` breaks at the `EndOfFile` token without dispatching it — `src/Darkraise/Text/Html/Parsing/HtmlTreeBuilder.cs`, `Build`, read 2026-12-12; `ProcessInBody` has no case for it.
- `OpfReader` takes an EPUB 3 meta's text from the element body and `OpfWriter` writes EPUB 3 metas in the body form — `Format/Readers/OpfReader.cs` (`Metas =` initializer), `Format/Writers/OpfWriter.cs` (`case EpubVersion.Epub3: element.Add(meta.Text)`), read 2026-12-12.
- `ContentType.ContentTypeToMimeType` has no `Other` key — `src/Darkraise/Documents/Epub/Format/ContentType.cs`, read 2026-12-12.
- The `WaitSleepJoin` state of a thread blocked on `System.Threading.Lock` under NativeAOT — unverified — Task 5 verifies it (the A11 test's duration on both hosts; the bounded wait makes the assertion valid either way).
- No existing test depends on a loop's synchronous first step — Fable spec review round 1 read every caller of a loop `Start` and of `JobServer.StartAsync` (report `.dforge/spec-review-2026-12-12-m2-review-residuals-design-1-report.md`); Task 4's `Jobs` run confirms it.
- Plan review assumptions scored 13 (borderline): its two findings there (A12's observation on a clock that does not drive polling, Task 7's test floor) are fixed in Tasks 5 and 7; no second round, because no score was 8 or below.

## Task index

1. EPUB writer media types
2. EPUB meta form and cover precedence
3. HTML end of file before the body
4. Job loops start on the thread pool
5. Job server start, stop and dispose under the lock
6. Jobs tests that cannot fail
7. Whole-suite verification

---

### Task 1: EPUB writer media types

**Files:**
- Modify: `src/Darkraise/Documents/Epub/EpubWriter.cs`
- Modify: `CHANGELOG.md`
- Test: `tests/Darkraise.Core.Tests/Documents/Epub/EpubWriterTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C1

**Items:** 31

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

- `T/Documents/Epub/EpubWriterTests.cs::AddFile_with_a_media_type_writes_it_to_the_manifest_and_reads_back` (unit): given a new `EpubWriter` with a title and one chapter, `AddFile("audio/track.mp3", bytes, "audio/mpeg")`, `Write()` and `EpubReader` on the bytes, asserts the OPF manifest holds an item with `href` `audio/track.mp3` and `media-type` `audio/mpeg`, and the read book's other resources hold that href with `MimeType` `audio/mpeg` and the same bytes (A1); fails today because the overload does not exist.
- `...::AddFile_with_a_known_media_type_files_it_by_its_enum_value` (unit): given `AddFile("styles/extra.css", bytes, "text/css")` and `AddFile("styles/upper.css", bytes, "Text/CSS")` on `new EpubWriter(book)` over a read book, asserts both appear in `book.Resources.Css` and the written OPF's `media-type` attributes are `text/css` and `Text/CSS` (A2); fails today because the overload does not exist.
- `...::AddFile_refuses_Other_naming_the_media_type_overload` (unit, theory over the byte and string overloads): asserts `ArgumentException` with `ParamName` `type` and a message containing `AddFile(string, byte[], string)`, and that `Write()` output has the same manifest item count as without the call (A3); fails today with `KeyNotFoundException`.
- `...::AddFile_refuses_a_malformed_media_type` (unit, theory): null → `ArgumentNullException`; `""`, `"   "`, `"audio"`, `"audio/"`, `"/mpeg"`, `"audio/mp/eg"`, `"audio/ mpeg"`, `"text/html;charset=utf-8"` → `ArgumentException`, each with `ParamName` `mediaType` and no manifest item added (A4); fails today because the overload does not exist.
- `...::AddFile_files_legacy_types_as_other_and_refuses_the_ncx` (unit, theory): `application/x-dtbook+xml`, `text/x-oeb1-document`, `text/x-oeb1-css`, and `EpubContentType.Dtbook`, `Oeb1Document`, `Oeb1Css`, land among the book's other resources with that media type; `application/x-dtbncx+xml` and `EpubContentType.DtbookNcx` throw `ArgumentException` whose message contains `the writer generates the NCX` and add nothing; `(EpubContentType)0` throws `ArgumentOutOfRangeException` with `ParamName` `type` (A18); fails today with `InvalidOperationException` and `KeyNotFoundException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~EpubWriterTests"`
Expected: the new tests fail (compile error for the missing overload first: add an empty stub that throws `NotImplementedException` to see each fail on its assertion), the existing ones pass.

- [ ] **Step 3: Implement**

1. In `EpubWriter`, add the public overload of C1. Validate `filename` and `content` as `AddFile(string, byte[], EpubContentType)` does, then `mediaType` per C1, before any state changes. Look up the enum value with an ASCII-case-insensitive comparison over `ContentType.MimeTypeToContentType` (fall back to `Other`); keep the string as given for `MimeType`.
2. Move the resource filing and the manifest item into one private method taking the file, its `EpubContentType` and its media type string, called by all overloads. Its switch: CSS, fonts and images as today; `Xml`, `Xhtml11`, `Other`, `Dtbook`, `Oeb1Document`, `Oeb1Css` into `resources.Other`; `DtbookNcx` throws per C1; the default branch throws `ArgumentOutOfRangeException` naming `type`.
3. The two `EpubContentType` overloads check `type` first: `Other` and `DtbookNcx` throw per C1, an undefined value throws `ArgumentOutOfRangeException`; only then read `ContentType.ContentTypeToMimeType[type]`.
4. `CHANGELOG.md`: one line naming the new overload, the `ArgumentException` for `Other` and `DtbookNcx`, and `Dtbook`, `Oeb1Document`, `Oeb1Css` now accepted.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Documents"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Documents/Epub/EpubWriter.cs tests/Darkraise.Core.Tests/Documents/Epub/EpubWriterTests.cs CHANGELOG.md
git commit -m "fix(epub): add files by media type"
```

### Task 2: EPUB meta form and cover precedence

**Files:**
- Modify: `src/Darkraise/Documents/Epub/Format/Readers/OpfReader.cs`
- Modify: `src/Darkraise/Documents/Epub/Format/Writers/OpfWriter.cs`
- Modify: `src/Darkraise/Documents/Epub/Format/OpfDocument.cs`
- Modify: `CHANGELOG.md`
- Test: `tests/Darkraise.Core.Tests/Documents/Epub/EpubPackageCoverTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 42

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

Fixtures are built in the test as zip bytes with a `mimetype`, `META-INF/container.xml`, an EPUB 3 OPF (`version="3.0"`, a nav document) and the images named; the neighbouring tests' helpers in `EpubPackageCoverTests.cs` are reused where they exist.

- `T/Documents/Epub/EpubPackageCoverTests.cs::Epub3_legacy_cover_meta_names_the_cover` (unit): given an EPUB 3 package whose only cover marker is `<meta name="cover" content="img"/>` naming manifest item `img` (no `cover-image` property), asserts `EpubReader` gives `CoverImage` equal to that image's bytes and `EpubPackageProbe.ReadCoverAsync` returns the same bytes (A5); fails today because the meta's text is read from the empty body.
- `...::Epub3_legacy_fixed_layout_meta_reads_as_pre_paginated` (unit): given `<meta name="fixed-layout" content="true"/>` and no `rendition:layout` property, asserts `EpubPackage.RenditionLayout` is `pre-paginated` (A6); fails today (reads `reflowable`).
- `...::Epub3_resave_keeps_the_content_attribute_and_the_property_body` (unit): given the package of A5 plus `<meta property="dcterms:modified">2026-01-02T03:04:05Z</meta>`, read, `new EpubWriter(book)`, `Write()`, asserts the written OPF's cover meta has `content="img"` and no text node, and the `dcterms:modified` meta's body is `2026-01-02T03:04:05Z` with no `content` attribute (A7); fails today because the writer writes `<meta name="cover"/>`.
- `...::Epub3_cover_property_outranks_the_legacy_meta_and_replacing_it_reads_back` (unit): given an EPUB 3 package whose `cover` meta names image A (id `legacy-cover`, path `images/a.png`) while the `cover-image` property is on image B (id `b`, path `images/b.png`), asserts `CoverImage` is B; then `RemoveCover`, `SetCover(newBytes, ImageFormat.Png)`, `Write()`, and `EpubReader` on the result opens it, its manifest ids are unique, its `CoverImage` is `newBytes`, and it still holds `images/a.png` (A19); fails today at the re-read: `RemoveCover` drops B's file but leaves its manifest item (`DeleteCoverItem("")` matches nothing), so `EpubReader` throws `EpubParseException` `manifest file … not found in archive`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~EpubPackageCoverTests"`
Expected: the four new tests fail on their assertions.

- [ ] **Step 3: Implement**

1. `OpfReader`, the `Metas` initializer: `Text` is the `content` attribute when present (either version); otherwise the element body in EPUB 3, null in EPUB 2.
2. `OpfWriter`, the meta loop: in EPUB 3, a meta with a non-empty `Name` and a null or empty `Property` writes `Text` as a `content` attribute (none when `Text` is null); every other EPUB 3 meta keeps the body form; EPUB 2 unchanged.
3. `OpfDocument.FindCoverPath`: in EPUB 3 (`EpubVersion`), the `cover-image` property item first, then the meta's item; in EPUB 2 the meta's item first, then the property item.
4. `OpfDocument.FindAndRemoveCover`: take the path from `FindCoverPath`, remove the manifest item whose `Href` equals it and the `cover` meta, and return the path; an item the meta names that is not the cover stays.
5. `CHANGELOG.md`: one line for EPUB 3 `name`/`content` metas read and kept, and one for the EPUB 3 cover read from the `cover-image` property first.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Documents"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Documents/Epub/Format/Readers/OpfReader.cs src/Darkraise/Documents/Epub/Format/Writers/OpfWriter.cs src/Darkraise/Documents/Epub/Format/OpfDocument.cs tests/Darkraise.Core.Tests/Documents/Epub/EpubPackageCoverTests.cs CHANGELOG.md
git commit -m "fix(epub): keep EPUB 3 legacy metas"
```

### Task 3: HTML end of file before the body

**Files:**
- Modify: `src/Darkraise/Text/Html/Parsing/HtmlTreeBuilder.cs`
- Modify: `CHANGELOG.md`
- Test: `tests/Darkraise.Core.Tests/Text/Html/HtmlParserTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 43

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

- `T/Text/Html/HtmlParserTests.cs::Parse_input_ending_before_the_body_gets_html_head_and_body` (unit, theory over `""`, `"   "`, `"<!DOCTYPE html>"`, `"<!-- c -->"`, `"<title>x</title>"`, `"<head></head>"`): asserts the document's `html` element has exactly the element children `head` then `body`, `Body` is non-null; for the doctype row the doctype precedes `html`; for the comment row the comment is the first child of `html`, before `head`; for the title row the `title` is in `head` (A8). This replaces `Parse_EmptyString_ReturnsEmptyDocument`, whose check it contradicts. Fails today because `Body` is null.
- `...::Parse_unclosed_head_content_puts_the_body_under_html` (unit, theory over `"<title>x"`, `"<head><template>"`, `"<head><noscript>"`, `"<head></head><template>"`): asserts `Body.ParentNode` is the `html` element; the `title` (text `x`), `template`, `noscript` and `template` respectively are in `head` (A9); fails today because `Body` is null.
- `...::Parse_input_reaching_the_body_is_unchanged` (unit): asserts `Parse("<p>a</p>").ToHtml()` and `Parse("<table><tr><td>a").ToHtml()` equal the strings they produce on `master` at `96d436663` (record them by running the current code before Step 3, and write them inline), `Parse("<frameset></frameset>").Body` is null, and `Parse((string)null!)` has no child nodes (A10, a pin: passes before and after).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~HtmlParserTests"`
Expected: the A8 and A9 tests fail on `Body` being null; the A10 pin passes.

- [ ] **Step 3: Implement**

In `HtmlTreeBuilder.Build`, at the `EndOfFile` token, before breaking out, apply spec §3.3 steps 1 to 3 in order: in `Text` mode pop the current element and set the mode to `_originalMode`; in `InHead` pop every element above `_headElement`; in `AfterHead` pop every element above the root `html`; then, if the mode is `Initial`, `BeforeHtml`, `BeforeHead`, `InHead`, `InHeadNoscript` or `AfterHead`, call `DispatchToken(token)` once inside the existing `try`. No loop. `BuildFragment` is not changed. `CHANGELOG.md`: one line for `html`, `head` and `body` built for input that ends before the body.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Text.Html|FullyQualifiedName~Documents|FullyQualifiedName~Crawling|FullyQualifiedName~Net"`
Expected: PASS. A failing existing test is updated only if it pins the tree of an input that ends before the body (the Global Constraints' Task 3 exception), and is named in the ledger line.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Text/Html/Parsing/HtmlTreeBuilder.cs tests/Darkraise.Core.Tests/Text/Html/HtmlParserTests.cs CHANGELOG.md
git commit -m "fix(html): build the body at end of file"
```

### Task 4: Job loops start on the thread pool

**Files:**
- Modify: `src/Darkraise/Jobs/Server/JobWorker.cs`
- Modify: `src/Darkraise/Jobs/Server/ScheduledJobPoller.cs`
- Modify: `src/Darkraise/Jobs/Server/RecurringJobScheduler.cs`
- Modify: `src/Darkraise/Jobs/Server/MaintenanceTask.cs`
- Test: `tests/Darkraise.Core.Tests/Jobs/Server/JobServerShutdownTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C2

**Items:** 36

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 3 = 6

**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `T/Jobs/Server/JobServerShutdownTests.cs::Start_returns_while_a_fetch_blocks_and_a_stop_completes_after_it` (integration): given a `JobServer` over an `IJobStorage` decorator whose `FetchNextJobAsync` blocks its calling thread on a `ManualResetEventSlim` (forwarding the rest to the class's storage), asserts `StartAsync()` returns within the class's `Bound` without the event set; then `StopAsync()` returns a task without blocking (the call returns within `Bound`), the task is not completed before the event is set, completes within `Bound` after it, and `IsRunning` is false (A17); fails today because `JobWorker.Start` runs `RunAsync` up to the blocking fetch on the starting thread, so `StartAsync` never returns while the event is unset (run `StartAsync` on a separate task and bound the wait, so the red run fails instead of hanging; set the event and stop the server in a `finally`, so a red run leaks no blocked task or live server).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~JobServerShutdownTests"`
Expected: the new test fails on the bounded `StartAsync` wait.

- [ ] **Step 3: Implement**

In each of the four `Start` methods, assign the task of `Task.Run(() => RunAsync(...), CancellationToken.None)` (for `MaintenanceTask`, `Task.WhenAll` of its two loops, each started that way) instead of calling the loop method directly. Signatures and `WaitAsync` methods are unchanged (C2). No `CHANGELOG.md` line here: Task 5 writes the §3.4 line, which names this change.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Jobs"`
Expected: PASS, the existing Jobs tests included.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Jobs/Server/JobWorker.cs src/Darkraise/Jobs/Server/ScheduledJobPoller.cs src/Darkraise/Jobs/Server/RecurringJobScheduler.cs src/Darkraise/Jobs/Server/MaintenanceTask.cs tests/Darkraise.Core.Tests/Jobs/Server/JobServerShutdownTests.cs
git commit -m "fix(jobs): start server loops on the thread pool"
```

### Task 5: Job server start, stop and dispose under the lock

**Files:**
- Modify: `src/Darkraise/Jobs/Server/JobServer.cs`
- Modify: `CHANGELOG.md`
- Test: `tests/Darkraise.Core.Tests/Jobs/Server/JobServerShutdownTests.cs`

**Interfaces:**
- Consumes: C2
- Produces: C3

**Items:** 36

**Depends on:** Task 4

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

Add C3's seam first (an empty invocation at the C3 point of today's code, which is outside the lock), so the tests compile and fail on behaviour.

- `T/Jobs/Server/JobServerShutdownTests.cs::Stop_during_start_waits_for_the_start_and_stops_the_server` (integration): given `StartingForTest` that starts `StopAsync` on a dedicated `Thread`, then waits until that call has returned or the thread's `ThreadState` has `WaitSleepJoin`, bounded at 1 s, and records whether the stop had completed by then (a `StopAsync` call that has not returned counts as not completed; the task is read after joining the thread); asserts it had not, then after `StartAsync` returns the stop task completes within `Bound` without an exception and `IsRunning` is false (A11). It fails on the pre-change order every time, because the stop sees `_cts` null and returns a completed task: run it before Step 3 and record the red run in the ledger line (A15). Also record the test's duration under the JIT and, in Step 4's NativeAOT run, under NativeAOT (the Assumptions' `WaitSleepJoin` check).
- Extend `T/Jobs/Server/JobServerShutdownTests.cs::A_start_that_throws_can_be_started_again` (integration, registry row: the existing public-constructor server over `FailingOnceScopeFactory`): add the assertion that `StopAsync()` after the failed start returns a completed task (A12; this row passes before the fix, a pin).
- `...::A_start_whose_start_line_throws_publishes_nothing` (integration): given the `Server()` helper and `_logger.ThrowOnce` set to throw on the `Job server started` line, asserts `StartAsync` throws that exception, `IsRunning` is false, `StopAsync()` returns a completed task, and a counter of `FetchNextJobAsync` calls on the test's storage decorator (add one to `RenewalProbeStorage` if it has none) stays 0 over a 200 ms wall-clock wait after a job is enqueued; then a second `StartAsync` runs the job exactly once (A12); fails today because the start line throws after every field is assigned, so the workers run and fetch.
- `...::Second_start_on_a_running_server_is_a_no_op` (integration): asserts the second `StartAsync()` returns a completed task, throws nothing, the start line `Job server started` appears once in the logger, and a job enqueued afterwards runs once (A13; a pin for the removed throw: passes before and after).
- `...::Start_during_dispose_throws_and_a_second_dispose_waits` (integration, theory over `Dispose` on a thread and `DisposeAsync`): given a running server whose one job blocks until released and a `ShutdownTimeout` on the `ManualClock`, starts the disposal, waits until the stop is armed (`WaitForArmedAsync`), asserts `StartAsync()` throws `ObjectDisposedException`; for the `DisposeAsync` row, a second `DisposeAsync()` is not completed while the first waits; after advancing the clock past `ShutdownTimeout` and releasing the job both disposals complete and `IsRunning` is false (A16); fails today because the start during the stop throws `InvalidOperationException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~JobServerShutdownTests"`
Expected: A11, the A12 logger row and A16 fail on their assertions; A13 passes.

- [ ] **Step 3: Implement**

1. `StartAsync`: one `lock (_stateGate)` from the checks to the return. Checks in order: `ObjectDisposedException.ThrowIf(_disposed, this)`; the existing stop-in-progress or cancelled-token `InvalidOperationException`; `_starting` returns `Task.CompletedTask`. Then read the registry and build the executor (a throw leaves every field and `_starting` as they were), invoke `StartingForTest`, set `_starting = true`, and inside a `try` assign and start `_cts`, `_abandonCts`, the workers, `_scanTask`, the poller, the scheduler and the maintenance task, and log the start line.
2. The `catch` of that `try`: copy `_cts` and `_abandonCts` to locals, null every field the start assigned and set `_starting` false inside the lock; after leaving the lock cancel both locals; rethrow. Structure the method so the cancel runs outside the `lock` statement.
3. Remove `if (IsRunning) throw new InvalidOperationException("Job server is already running.")` and the old `catch` that reset `_starting`.
4. `Dispose` and `DisposeAsync`: set `_disposed = true` inside `lock (_stateGate)`, then always call the stop as today, with no early return on `_disposed` (`StopAsync` returns the stop in progress to a second disposal, and a completed task when nothing runs). `Dispose` keeps its best-effort cancel in its `catch`.
5. `CHANGELOG.md`: one line: a `StopAsync` during a `StartAsync` waits for it and stops the server; a start after a dispose has begun throws `ObjectDisposedException`; the server's loops start on the thread pool, so job bodies no longer run on the thread that called `StartAsync`.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Jobs"`, then the NativeAOT publish and run of `darkraise-core-tests` filtered to `JobServerShutdownTests`: `export OUT=$(mktemp -d -p /root/tmp)` (create `/root/tmp` first), `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64 -o "$OUT" -m:2 --disable-build-servers`, `"$OUT/darkraise-core-tests" --filter JobServerShutdownTests`; delete `$OUT` afterwards.
Expected: PASS on both hosts; the A11 test's duration on each is recorded in the ledger line.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Jobs/Server/JobServer.cs tests/Darkraise.Core.Tests/Jobs/Server/JobServerShutdownTests.cs CHANGELOG.md
git commit -m "fix(jobs): start and dispose under the state lock"
```

### Task 6: Jobs tests that cannot fail

**Files:**
- Modify: `tests/Darkraise.Core.Tests/m2-merge-review-fixes.acceptance.cs`
- Modify: `tests/Darkraise.Core.Tests/Jobs/Server/JobServerShutdownTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 41, 35

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

- [ ] **Step 1: Extend the test `tests/Darkraise.Core.Tests/m2-merge-review-fixes.acceptance.cs::a11_maintenance_with_both_intervals_infinite_calls_no_store_method`**

a11 deliberately takes the shape of `MaintenanceTaskTests.Infinite_intervals_run_no_maintenance` (spec decision 4): it is the epic's acceptance test, so the overlap is intended.

- `T/m2-merge-review-fixes.acceptance.cs::a11_maintenance_with_both_intervals_infinite_calls_no_store_method` (integration): given first a control `MaintenanceTask` at a 1 ms interval over a second `RenewalProbeStorage`, run until it records a store call (bounded at 30 s), then the Infinite task run for 200 ms of wall-clock time before cancellation, asserts the control recorded at least one call and `probe.Calls` is 0 (A14). Show it can fail: temporarily map Infinite to 1 ms in both loops of `MaintenanceTask` (the `Task.Delay` calls in `RunPurgeAsync` and `RunSweepAsync`), see the test fail, revert, and record the red run in the ledger line.
- In `T/Jobs/Server/JobServerShutdownTests.cs`: remove the `Assert.False(stop.IsCompleted)` directly after `StopAsync` in `Stop_after_a_cancelled_start_token_waits_and_the_server_restarts`, and move the `Assert.False(first.IsCompleted)` after `Assert.Same(first, second)` in `Concurrent_stops_share_one_stop` to just after `WaitForArmedAsync(2)` (A20).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~a11_maintenance|FullyQualifiedName~JobServerShutdownTests"` with the temporary 1 ms mapping in place.
Expected: a11 fails on `probe.Calls`; revert the mapping.

- [ ] **Step 3: Implement**

The test edits of Step 1 are the change; no production code changes.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~a11_maintenance|FullyQualifiedName~JobServerShutdownTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Core.Tests/m2-merge-review-fixes.acceptance.cs tests/Darkraise.Core.Tests/Jobs/Server/JobServerShutdownTests.cs
git commit -m "test(jobs): make two weak assertions able to fail"
```

### Task 7: Whole-suite verification

**Files:**
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: none
- Produces: none

**Depends on:** Task 1, Task 2, Task 3, Task 4, Task 5, Task 6

**Evaluation:** files 0 - spec 2 - coupling 1 - risk 0 = 3

- [ ] **Step 1: No new test, because the task adds no behaviour; the whole-suite run of every existing test catches interactions between tasks (Task 3's body for every short document against the HTML and crawling suites, Tasks 4 and 5 against every jobs and data-store test)**

- [ ] **Step 2: Run the whole suite and the checks**

Run: `timeout 3000 tools/test.sh --project core --exclude-trait Category=Corpus`, then `timeout 900 tools/warnings.sh core`, then `python3 -m unittest discover -s tools/tests -v`, then `mkdir -p /root/tmp && export OUT=$(mktemp -d -p /root/tmp)`, `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64 -o "$OUT" -m:2 --disable-build-servers`, `"$OUT/darkraise-core-tests" --not-trait Category=Timing --minimum-expected-tests 4152` (CI's floor under the same filter), and `rm -rf "$OUT"`.
Expected: every suite passes; no warning added; the NativeAOT publish has no trim or AOT warning and its run passes. A failure in a class no task touched is compared with `master` and reported, not fixed.

- [ ] **Step 3: Check the CHANGELOG against spec §3.6**

Read `CHANGELOG.md` Unreleased: the lines spec §3.6 lists are present (A21); add any missing line.

- [ ] **Step 4: Commit**

```bash
git add CHANGELOG.md
git commit -m "docs(changelog): complete the M2 residuals lines"
```

Skip the commit when Step 3 changed nothing.
