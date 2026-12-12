# M2 merge-review fixes Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Resolve rows 1 to 22 and 25 to 27 of the M2 merge-review register: each code defect fixed with a regression test seen failing first, the documentation rows written, the by-design rows recorded.

**Architecture:** Thirteen independent slices across the portable core: XPath document order numbers each tree at most twice per evaluation; `HtmlWriter` walks with an explicit stack and refuses raw text holding its own end tag; EPUB caps XML depth at load and wraps parse failures; the jobs module validates its timeouts and intervals, stops a deleted local body, purges history files before records and gives stop its own state; the service container refuses to track after its tracker drained; the proxy fetch is capped and timed; then one documentation task and one verification task.

**Tech Stack:** .NET 10, BCL only in `Darkraise`; `Darkraise.Testing` in `tests/Darkraise.Core.Tests` (JIT and NativeAOT); `tools/test.sh`; GitHub Actions only at the merge gates.

**Spec:** docs/dforge/specs/2026-12-12-m2-merge-review-fixes-design.md

**Execution:** inline — `claude --model opus --effort high` — Task 3 totals 8 (raw-text injection, risk 3) and four more tasks carry risk 3 (Tasks 6, 8, 9, 10)

**Parallelism:** sequential — inline execution

**Task check:** none — the task's own tests

**Integration check:** `timeout 3000 tools/test.sh --project core --exclude-trait Category=Corpus`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-improvement` on `feat/framework-m2-review-fixes`
**Plan review:** 2026-12-12 — dforge:judge-opus — executability 17 / coherence 18 / coverage 17 / assumptions 16 (round 2)

## Global Constraints

- Every change is in `src/Darkraise` (portable core), `CHANGELOG.md`, `CLAUDE.md` and `docs/dforge/registers`. Nothing changes under `src/Darkraise/{Imaging,Data}`, `src/Darkraise.Win32UI` or the editor. No public type is added; the public behaviour that changes is exactly the spec's decision 1 list.
- Each regression test is run and seen to fail on the code before its fix (spec §4). The pins named in a task (A2, A11's Infinite clause, A13, A15, A31) pass before and after. A test that cannot fail before its fix is reported in the task's ledger line, not kept silently.
- An existing test changes only where a task names it. An existing test, acceptance tests of earlier epics included (`tests/Darkraise.Core.Tests/*.acceptance.cs`), that pins behaviour this spec changes is updated in the same task and named in its ledger line; any other existing test that fails means the code is wrong.
- Tests go to `tests/Darkraise.Core.Tests`, beside the neighbouring test class named in each task, on `Darkraise.Testing` with the usings the neighbouring files have (never `using Xunit;`), so each runs under the JIT and in the NativeAOT host. No test sleeps on the wall clock: jobs tests use `ManualClock` (`tests/Darkraise.Core.Tests/ManualClock.cs`), call `MaintenanceTask.SweepAbandonedJobsAsync` directly, and drive renewals through `RenewalProbeStorage`. No new test carries `Category=Timing`.
- Internals are reachable from the core tests (`InternalsVisibleTo darkraise-core-tests`, `src/Darkraise/Darkraise.csproj:25`); a seam a task adds is `internal`.
- `Assert.Throws<T>` matches the exact type. A cancellation is asserted with `Assert.ThrowsAny<OperationCanceledException>`.
- `Darkraise` stays BCL-only with no native import, `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`: a change adds no warning (`tools/warnings.sh core`).
- Builds and test runs on this host run under the memory cap with an explicit timeout. `tools/test.sh` applies the cap itself; a filtered run is `timeout 1800 tools/test.sh --project core "FullyQualifiedName~<text>"` (alternatives joined with `|`, each starting `FullyQualifiedName~`). Any other `dotnet` command is wrapped as `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout <s> <command> -m:2 --disable-build-servers` (this is a linked worktree: no `dotnet build-server shutdown`). Never run two core suites at once (earlyoom ends both, exit 143).
- Each behaviour change a task makes gets its `CHANGELOG.md` line under `## [Unreleased]`, `### Changed`, in that task (spec §3.8 list items 1 to 13); `CLAUDE.md` lines named in a task are written in that task.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Comments: none by default; one only where the reason is not obvious from the code. Existing comments stay unless their code goes or they become wrong.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period, no attribution line. `docs/dforge` is git-ignored: its files are staged with `git add -f`. Run each git command as its own plain call (the worktree guard refuses chained git commands).
- Pushes: none. `Early CI: none`, so every heavy command of this run runs on this machine; the pushed CI run belongs to the merge gates (`docs/dforge/gates.md`), after the run. Never `master`, never a tag, no merge (`Finish: keep`), no other worktree (`Worktree: in-place`).
- The run is unattended: nothing is asked of the owner. A choice the spec does not settle goes up the ruling ladder and is recorded with `scripts/auto-run ruling add`. Kill only processes this session started; wait for long commands as background tasks, never in a sleep loop.
- Windows Git Bash: a native program (`git.exe`, `jq.exe`) given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

Spec sections are cited as §n, decisions as D<n>, acceptance statements as A<n>. `T` is `tests/Darkraise.Core.Tests`.

- **C1 XPath counters** (Task 1). `XPathDocumentOrder` gains `internal int NumberedNodes { get; }` (cumulative count of numbering operations, one per node or attribute numbered, re-numbering counted again) and `internal int AncestorSteps { get; }` (cumulative count of parent links followed while finding lowest common ancestors). A number is the pair (the tree's first-met index, the position in that tree's current numbering).
- **C2 Iterative writer** (Task 2, consumed by Task 3). `HtmlWriter`'s element walk is one loop over an explicit stack of frames (node, depth, raw-text flag, phase: start tag due, children in progress, end tag due). `MaxDepth` is removed. With `Indent = true`, the indentation level used is `Math.Min(depth, 1024)`.
- **C3 Raw-text refusal** (Task 3). Raw-text elements are those `HtmlConstants.IsRawTextElement` names whose text the writer writes verbatim: `script`, `style`, `xmp`. Refused sequence: `</` + the element's local name (ordinal, case-insensitive) + one of U+0009, U+000A, U+000C, U+000D, U+0020, `/`, `>`. Exception: `HtmlDomException` with message `The content of a <{name}> element contains its own end tag and cannot be written as raw text.` `ToString()` of `HtmlDocument` and `HtmlElement` never throws for it and writes the refused element's serialised content with `&`, `<` and `>` escaped as `&amp;`, `&lt;`, `&gt;`.
- **C4 EPUB XML depth** (Task 4). `ZipArchiveExt.LoadXml` and `LoadHtml` pass the entry path down to `LoadXDocumentWithoutDtd`, which reads in one pass through a depth-checking `XmlReader` and throws `EpubParseException` with message `XML nesting deeper than 256 levels in '{entryPath}'.` when `XmlReader.Depth + 1` exceeds 256 on any element (the root element is level 1).
- **C5 Jobs ranges** (Task 6). `JobsOptions.AbandonedJobTimeout` setter: `ArgumentOutOfRangeException` (param name `AbandonedJobTimeout`, message `AbandonedJobTimeout must be Timeout.InfiniteTimeSpan or positive.`) for zero and every negative value other than `Timeout.InfiniteTimeSpan`. `MaintenanceInterval` and `AbandonedJobSweepInterval` setters: `ArgumentOutOfRangeException` (param name the property, message `<Property> must be Timeout.InfiniteTimeSpan or between 1 and 4294967294 milliseconds.`) for any value other than Infinite outside 1 ms to 4,294,967,294 ms. On refusal the value is unchanged.
- **C6 Log lines** (Tasks 7, 8, 11, 12). Exact texts: delete stop, Information: `Job {id} stopped after being deleted`; lost-claim read failure suffix: ` Reading the job to describe it failed: {exception message}`; purge kept, Warning: `Job {id} was not purged: '{file}' could not be deleted; the next purge tries again.`; missing `jobs.json` restored, Warning: `Job storage file '{path}' was missing and was restored from '{backupPath}': a write was interrupted or the file was removed. The last change to the file may be lost.`; only-`0.0.0.0` provider, Warning: `Provider '{name}' failed: it returned only 0.0.0.0 hosts`; settings first read failed, Warning: `Settings file unreadable ({path}); using defaults, and every save is refused until the next start.`
- **C7 Tracker** (Task 10). `DisposableTracker` gains `internal bool TryTrack(object instance)`: false once `Drain` has run (a closed flag set under the tracker's lock), else tracks a disposable instance and returns true (a non-disposable instance returns true untracked). An internal test hook `Action? BeforeTrackForTest` on `ServiceScope` and on `ServiceContainer` runs between a factory's return and the `TryTrack` call. `ServiceScope.GetOrCreate` and the container's singleton path check `_disposed` before taking the per-service lock and again inside it before the factory, throwing `ObjectDisposedException`.
- **C8 Server stop/start** (Task 9). `JobServer.StartAsync` throws `InvalidOperationException` with message `The job server is stopping or its start token was cancelled; await StopAsync before starting it again.` while its source is cancelled and the stop has not finished.
- **C10 Serialisation paths** (Task 3). `HtmlSerialisationPaths` gains `internal static IReadOnlyList<(string Path, bool IsToString, bool IsWholeElement, Func<string> Write)> Deferred(HtmlDocument doc, HtmlElement element)`: one entry per path `All` covers today, each run only when called, with no assertion on the element's children; an entry that writes a text node finds it inside its `Write` (the element's first text child), never while the list is built; `IsWholeElement` is true for the Document, Element and Inner kinds. `All` keeps its signature and results for its existing callers.
- **C9 Proxy fetch** (Task 11). `HttpProxyProviderBase.MaxFetchBytes` is an `internal const long` of `16 * 1024 * 1024`.

## Assumptions (evidence)

- The writer's only per-level recursion is `WriteNodeTo`, `WriteElement` and `WriteChildren`; `ParentIsRaw`, `InnerMarkup`, the representability probe, `HasBlockChildren` and `CanOmitClosingTag` do not recurse, and `Save` writes `OuterMarkup` — Fable spec review, 2026-12-12 (`src/Darkraise/Text/Html/Serialization/HtmlWriter.cs:321-423, 477-568, 791-944`; `src/Darkraise/Text/Html/Core/HtmlDocument.cs:370-388`).
- `HtmlNode.AppendChild`'s cycle check walks the new parent's ancestors iteratively (`src/Darkraise/Text/Html/Core/HtmlNode.cs:462-471`), so a test builds a 100,000-level document bottom-up (wrap the current root in a new detached parent) in linear time.
- The two-pass XPath bound holds (A35, A36): unverified — Task 1 verifies it.
- The maintenance loops wait with `Task.Delay` on the system clock, not the `TimeProvider` (`src/Darkraise/Jobs/Server/MaintenanceTask.cs:60, 92`), so tests call `SweepAbandonedJobsAsync` directly and A11's Infinite clause is observed through store calls.
- `Task.Delay` truncating sub-millisecond values is not relied on: Task 6 refuses every positive value under 1 ms.
- A `playOrder` of `99999999999` escapes `EpubReader.Read` as `OverflowException` today: unverified (Fable recalled it) — Task 5's failing run shows what escapes, and the wrap list covers both `OverflowException` and `FormatException`.
- `tests/Darkraise.Core.Tests/Text/Html/HtmlSerialisationPaths.cs` asserts that the element under test has one text child (line 48), so Task 3 adds multi-child cases beside it.
- `HttpContent.LoadIntoBufferAsync(long, CancellationToken)` exists on net10.0 and throws `HttpRequestException` past its limit: unverified — Task 11's build and `A_body_over_16_MiB_is_a_failed_fetch` verify it.
- Existing tests pin wording this plan changes: `T/Jobs/Storage/DurableJsonFileTests.cs:126` (restore message, Task 8), `T/Settings/SettingsStoreDurabilityTests.cs:600` (settings warning, Task 12), `T/Jobs/Server/JobExecutorRenewalTests.cs:238` (zero-timeout renewal, Task 6), `T/Text/Html/HtmlTextModelTests.cs` `Nesting_deeper_than_the_limit_throws` (Task 2) — each task names and updates its own.
- The per-epic acceptance file (`T/m2-merge-review-fixes.acceptance.cs`, spec §4) is written by the run's acceptance QA at the final review from the spec's acceptance text, as the earlier M2 files were (`T/settings-di-utility-defects.acceptance.cs:14`, "written from the spec's acceptance text"); no task writes it, and the tasks' own tests are the regression tests.
- Indented output under the 1,024-level cap is about 815 million characters for 100,000 levels at `IndentSize` 4 (`HtmlWriterOptions.cs:52`, `HtmlWriter.cs:490-523, 867`), so spec A14's indented clause was amended at plan review to 5,000 levels and 41,120,000 characters (auto-run ruling, 2026-12-12).
- The integration check was green on `master` at the M2 rulings merge (`1d069b0ee`, push run 48938352866 green for gates 1-5, 11, 12 per the handoff of 2026-12-12); a failure in a class no task touched is reported, not fixed.

## Task index

1. XPath numbers each tree at most twice
2. HtmlWriter walks with an explicit stack
3. Raw text holding its own end tag is refused
4. EPUB copy, XML depth and default limits
5. EpubReader throws only EpubParseException
6. Jobs timeouts and maintenance intervals
7. Delete stops a local body; lost-claim warning
8. Purge files before records; restore message
9. JobServer stop and restart after a cancelled start
10. Container refuses to track after Dispose
11. Proxy fetch cap and timeout; 0.0.0.0 providers
12. Settings load warning names the refused saves
13. Documentation rows and registers
14. Whole-suite verification

---

### Task 1: XPath numbers each tree at most twice

**Files:**
- Modify: `src/Darkraise/Text/Html/XPath/XPathDocumentOrder.cs`
- Test: `tests/Darkraise.Core.Tests/Text/Html/XPathOrderTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C1

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

- `T/Text/Html/XPathOrderTests.cs::A_per_row_query_numbers_only_that_row` (unit): given an `HtmlDocument` holding a table of 1,000 `tr`, each `<td><a/></td><td><a/></td>`, and one `XPathDocumentOrder` passed through `new XPathEvaluationContext(row500, 1, 1, null, order)` to `XPathParser.Parse("td/a").Evaluate`, asserts the result is row 500's two `a` elements in document order and `order.NumberedNodes <= 5`; fails today because `NumberOf` numbers the whole document (about 5,000 nodes).
- `T/Text/Html/XPathOrderTests.cs::A_document_query_numbers_each_node_at_most_once` (unit): same table, `//tr/td/a` evaluated from the document with one order, asserts 2,000 links in document order and `NumberedNodes` at most the document's node count (count every node and attribute by an iterative walk in the test); a pin (A30) that passes before and after, since today numbers the document once per evaluation.
- `T/Text/Html/XPathOrderTests.cs::A_deep_chain_costs_linear_work` (unit): a chain of 20,000 nested `div` built bottom-up, `//div/div` from the document, asserts the result is the 19,999 inner `div`s in document order and `NumberedNodes + AncestorSteps <= 4 * 20,001`; a guard (A35): today's one full numbering per evaluation meets it, and it fails if the new algorithm loses its bound.
- `T/Text/Html/XPathOrderTests.cs::A_predicate_query_numbers_each_node_at_most_twice` (unit): A1's table, `//tr[td/a]/td`, asserts 2,000 `td` in document order and `NumberedNodes <= 2 *` the document's node count; a guard (A36), as the previous one.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~XPathOrderTests"`
Expected: FAIL — the build fails on the missing `NumberedNodes`/`AncestorSteps`; with the two properties added as plain counters over today's algorithm (not committed), `A_per_row_query_numbers_only_that_row` fails with `NumberedNodes` about 5,000.

- [ ] **Step 3: Implement**

1. In `XPathDocumentOrder`, keep the per-instance cache. Per tree keep its first-met index and whether its current numbering is the whole tree. `Sort(List<HtmlNode>)`: when every node already has a number, sort by the pair (tree index, position) without walking ancestors. Otherwise, for a tree met for the first time, find the lowest common ancestor of this call's nodes of that tree (attribute → owner element), walking parents and stopping each walk at the first ancestor already visited in this call, counting each step in `AncestorSteps`; number that ancestor's subtree iteratively, attributes after their element, counting each in `NumberedNodes`. For a tree already numbered from a subtree when a node of it has no number, number the whole tree from its root (second and last pass). Trees order by first meeting.
2. `LocationPath`, `UnionExpression` and `XPathEvaluationContext` are unchanged; results of every existing XPath test are unchanged (A2).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~XPath"`
Expected: PASS, every existing XPath test included (A2, pin).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Text/Html/XPath/XPathDocumentOrder.cs tests/Darkraise.Core.Tests/Text/Html/XPathOrderTests.cs
git commit -m "perf(html): number an XPath tree at most twice"
```

### Task 2: HtmlWriter walks with an explicit stack

**Files:**
- Modify: `src/Darkraise/Text/Html/Serialization/HtmlWriter.cs`
- Modify: `src/Darkraise/Text/Html/Core/HtmlNode.cs`
- Modify: `src/Darkraise/Text/Html/Core/HtmlDocument.cs`
- Modify: `CHANGELOG.md`
- Test: `tests/Darkraise.Core.Tests/Text/Html/HtmlTextModelTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C2

**Items:** 6

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `T/Text/Html/HtmlTextModelTests.cs::A_document_100000_levels_deep_is_written` (unit), replacing `Nesting_deeper_than_the_limit_throws`: a document whose body holds 100,000 nested `div` built bottom-up through the DOM, asserts `ToHtml()`, `OuterHtml` of the body, `InnerHtml` of the body and `Save(Stream)` to a `MemoryStream` each complete without an exception and each output contains `<div>` 100,000 times and `</div>` 100,000 times; fails today with `InvalidOperationException` ("exceeded maximum nesting depth of 1024").
- `T/Text/Html/HtmlTextModelTests.cs::Indented_output_of_a_deep_document_stays_linear` (unit): a document 5,000 `div` levels deep written with `HtmlWriterOptions` `Indent = true` and the default `IndentSize` of 4, asserts no exception and output length at most 41,120,000 characters; fails today with the depth exception, and fails without the 1,024-level indentation cap (about 100 million characters).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~HtmlTextModelTests"`
Expected: FAIL — both tests throw `InvalidOperationException`.

- [ ] **Step 3: Implement**

1. Replace the recursion `WriteNodeTo` → `WriteElement` → `WriteChildren` → `WriteNodeTo` with one loop over an explicit stack of frames as C2 states; the start-tag, end-tag, optional-closing-tag, block-children and indentation decisions are the ones the recursive methods make today, in the same order, so output is byte-identical (A15).
2. Remove `MaxDepth` and its throw. `WriteIndent` uses `Math.Min(depth, 1024)`.
3. Correct the xmldoc of `HtmlNode.OuterHtml`/`InnerHtml` (`HtmlNode.cs:126-135`) and `HtmlDocument`'s serialisation members (`HtmlDocument.cs:357-410`) that state the 1,024-level throw; correct the CHANGELOG line "than 1,024 levels, as `HtmlWriter` does" (spec §3.8 item 1).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Text.Html"`
Expected: PASS, every existing serialisation and `HtmlSerialisationPaths` test included (A15, pin).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Text/Html/Serialization/HtmlWriter.cs src/Darkraise/Text/Html/Core/HtmlNode.cs src/Darkraise/Text/Html/Core/HtmlDocument.cs CHANGELOG.md tests/Darkraise.Core.Tests/Text/Html/HtmlTextModelTests.cs
git commit -m "fix(html): write any nesting depth without recursion"
```

### Task 3: Raw text holding its own end tag is refused

**Files:**
- Modify: `src/Darkraise/Text/Html/Serialization/HtmlWriter.cs`
- Modify: `src/Darkraise/Text/Html/Core/HtmlElement.cs`
- Modify: `src/Darkraise/Text/Html/Core/HtmlDocument.cs`
- Modify: `CHANGELOG.md`
- Test: `tests/Darkraise.Core.Tests/Text/Html/HtmlSerialisationPaths.cs`
- Test: `tests/Darkraise.Core.Tests/Text/Html/HtmlTextModelTests.cs`

**Interfaces:**
- Consumes: C2
- Produces: C3, C10

**Items:** 5

**Depends on:** Task 2

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `T/Text/Html/HtmlTextModelTests.cs::Raw_text_holding_its_own_end_tag_is_refused` (unit), theory over element `script`, `style`, `xmp` × terminator U+0009, U+000A, U+000C, U+000D, U+0020, `/`, `>` × name casing (lower, upper): one text child `x</{NAME}{terminator}<b>y</b>`, asserts every entry of `HtmlSerialisationPaths.Deferred` (C10) with `IsToString` false throws `HtmlDomException` with C3's message when its `Write` runs; fails today because the writer writes the text verbatim.
- `T/Text/Html/HtmlTextModelTests.cs::A_split_end_tag_is_refused` (unit), theory over the three elements × content shape (two text children `</scr` + `ipt>` with the name adjusted per element; a comment child holding `</{name}>`; a nested element of the same name): asserts every `Deferred` entry with `IsWholeElement` true throws `HtmlDomException`; fails today because each child is written on its own.
- `T/Text/Html/HtmlTextModelTests.cs::Raw_text_with_another_character_after_the_name_is_written` (unit): `script` text `a = "</scriptx>";`, asserts every path writes it unchanged and a reparse yields one `script` with that text; written as the A13 pin, passes before and after.
- `T/Text/Html/HtmlTextModelTests.cs::ToString_of_refused_raw_text_does_not_throw` (unit): a document and an element holding `script` text `</script><b>`, asserts `ToString()` returns without an exception and contains `&lt;/script&gt;&lt;b&gt;`; fails today because the text appears unescaped.
- In `HtmlSerialisationPaths.cs`, add `Deferred` per C10; `All` keeps its results for its existing callers.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~HtmlTextModelTests"`
Expected: FAIL — the refusal tests see no exception; the `ToString` test sees unescaped text; the `</scriptx` pin passes.

- [ ] **Step 3: Implement**

1. In the iterative walk, when a frame's element is a raw-text element (C3), serialise its children into a buffer, search the buffer for C3's refused sequence, throw C3's `HtmlDomException` if found, else write the buffer. A node written on its own whose parent is a raw-text element (`ParentIsRaw`) is checked over what that call writes.
2. `HtmlDocument.ToString()` and `HtmlElement.ToString()` catch nothing: they run the writer in a mode where a refused raw-text element's buffer is written escaped as C3 states; their xmldoc says so.
3. Add the CHANGELOG line of spec §3.8 item 2.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Text.Html"`
Expected: PASS, every parsed-document raw-text test unchanged (A13, pin).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Text/Html/Serialization/HtmlWriter.cs src/Darkraise/Text/Html/Core/HtmlElement.cs src/Darkraise/Text/Html/Core/HtmlDocument.cs CHANGELOG.md tests/Darkraise.Core.Tests/Text/Html/HtmlSerialisationPaths.cs tests/Darkraise.Core.Tests/Text/Html/HtmlTextModelTests.cs
git commit -m "fix(html): refuse raw text holding its end tag"
```

### Task 4: EPUB copy, XML depth and default limits

**Files:**
- Modify: `src/Darkraise/Documents/Epub/EpubWriter.cs`
- Modify: `src/Darkraise/Documents/Epub/Extensions/ZipArchiveExt.cs`
- Modify: `CHANGELOG.md`
- Test: `tests/Darkraise.Core.Tests/Documents/Epub/EpubWriterTests.cs`
- Test: `tests/Darkraise.Core.Tests/Documents/Epub/EpubPackageTests.cs`
- Test: `tests/Darkraise.Core.Tests/Documents/Epub/EpubReaderLimitsTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C4

**Items:** 2, 3, 10

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `T/Documents/Epub/EpubWriterTests.cs::MakeCopy_copies_a_book_read_with_raised_limits` (unit): an `EpubWriter` book with one chapter and `AddFile("zeros.bin", new byte[1 << 20], …)` written, read back with `new EpubPackageOptions(MaxCompressionRatio: 100_000)`, asserts `EpubWriter.MakeCopy` returns a book whose `zeros.bin` is 1,048,576 bytes; fails today with `EpubParseException` naming the compression ratio limit.
- `T/Documents/Epub/EpubPackageTests.cs::Xml_nested_deeper_than_256_levels_is_refused` (unit), theory over the container, OPF, nav and NCX documents: each built (through `EpubPackageFixture`) with its elements nested 257 deep, asserts `EpubReader.Read` throws `EpubParseException` with C4's message; fails today because the document loads.
- `T/Documents/Epub/EpubPackageTests.cs::An_ncx_256_levels_deep_reads_every_level` (unit): an NCX whose navPoints nest so that the deepest element is level 256, asserts the read succeeds and the chapter tree's depth equals the navPoint nesting; pin, passes before and after.
- `T/Documents/Epub/EpubPackageTests.cs::A_table_of_contents_100000_levels_deep_does_not_end_the_process` (unit): a nav of 100,000 nested `ol`/`li` with empty anchors, and an NCX of 100,000 nested navPoints, each asserts `EpubParseException`; run only after the fix (before it the stack overflow ends the test host), as spec §4 states.
- `T/Documents/Epub/EpubReaderLimitsTests.cs::The_default_size_limits_are_pinned` (unit): asserts `new EpubPackageOptions().MaxEntryBytes == 64L << 20` and `MaxExpandedBytes == 512L << 20`; a zip entry of 64 MiB + 1 zero bytes read with default options throws `EpubParseException` naming the per-entry size limit; an entry of exactly 64 MiB read with `MaxCompressionRatio: double.MaxValue` and the other limits default is not refused for its size. A test-only pin (row 10): it passes before and after and fails if a default changes.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~EpubWriterTests.MakeCopy|FullyQualifiedName~EpubPackageTests.Xml_nested|FullyQualifiedName~EpubPackageTests.An_ncx_256|FullyQualifiedName~EpubReaderLimitsTests"`
Expected: FAIL for `MakeCopy_copies_a_book_read_with_raised_limits` and the four `Xml_nested_deeper_than_256_levels_is_refused` rows; the pins pass. The 100,000-level test is not run before the fix.

- [ ] **Step 3: Implement**

1. `EpubWriter.MakeCopy` reads with `new EpubPackageOptions(int.MaxValue, long.MaxValue, long.MaxValue, double.MaxValue)`.
2. `ZipArchiveExt.LoadXml`/`LoadHtml` pass the entry path to `LoadXDocumentWithoutDtd`, which loads in one pass through a depth-checking `XmlReader` wrapper per C4; `DtdProcessing.Ignore` stays.
3. Add the CHANGELOG lines of spec §3.8 items 3 and 4.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Documents.Epub"`
Expected: PASS, the 100,000-level test included.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Documents/Epub/EpubWriter.cs src/Darkraise/Documents/Epub/Extensions/ZipArchiveExt.cs CHANGELOG.md tests/Darkraise.Core.Tests/Documents/Epub/EpubWriterTests.cs tests/Darkraise.Core.Tests/Documents/Epub/EpubPackageTests.cs tests/Darkraise.Core.Tests/Documents/Epub/EpubReaderLimitsTests.cs
git commit -m "fix(epub): cap XML depth and copy without limits"
```

### Task 5: EpubReader throws only EpubParseException

**Files:**
- Modify: `src/Darkraise/Documents/Epub/EpubPackage.cs`
- Modify: `CHANGELOG.md`
- Test: `tests/Darkraise.Core.Tests/Documents/Epub/EpubPackageTests.cs`

**Interfaces:**
- Consumes: C4
- Produces: none

**Items:** 7

**Depends on:** Task 4

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `T/Documents/Epub/EpubPackageTests.cs::Every_invalid_book_throws_EpubParseException` (unit), theory over: bytes that are not a zip archive; a zip whose OPF entry's deflate data is corrupt; malformed container, OPF, nav and NCX XML (one row each); two manifest items with one href where one is in the spine; two with one href where one is the cover image; two toc navs; an NCX navPoint without `content/@src`; a nav anchor with `href=""`; an OPF without `version`; `playOrder="x"`; `playOrder="99999999999"`; an unknown pageTarget `type`. Asserts `EpubReader.Read(bytes)` throws exactly `EpubParseException`, and for every row with an underlying exception its `InnerException` is not null; fails today because `InvalidDataException`, `XmlException`, `InvalidOperationException`, `ArgumentNullException`, `ArgumentException`, `FormatException` or `OverflowException` escapes (record which in the ledger line).
- `T/Documents/Epub/EpubPackageTests.cs::Caller_errors_stay_unwrapped` (unit): `new EpubPackageOptions(MaxEntries: 0)` passed to `EpubReader.Read` throws `ArgumentOutOfRangeException`; `ReadItem` on a disposed `EpubPackage` throws `ObjectDisposedException`; pin (A6), passes before and after.
- `T/Documents/Epub/EpubPackageTests.cs::A_style_sheet_declared_twice_reads` (unit): a manifest declaring one CSS file under two ids, neither in the spine nor the cover, asserts the read succeeds; pin (A31), passes before and after.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~EpubPackageTests.Every_invalid|FullyQualifiedName~EpubPackageTests.Caller_errors|FullyQualifiedName~EpubPackageTests.A_style_sheet"`
Expected: FAIL for the rows of `Every_invalid_book_throws_EpubParseException`; the two pins pass.

- [ ] **Step 3: Implement**

1. In the `EpubPackage` constructor, validate options first, outside the wrapped region.
2. Around `new ZipArchive(...)` catch only `InvalidDataException` and rethrow as `EpubParseException` with it as inner.
3. Around the rest of the constructor and `Materialize`, catch `InvalidDataException`, `XmlException`, `FormatException`, `OverflowException`, `ArgumentException` and `InvalidOperationException` when the exception is not `ObjectDisposedException` and not already `EpubParseException`, and rethrow as `EpubParseException` with it as inner.
4. Where a spine item or the cover resolves an href that two manifest items share, throw `EpubParseException` naming the href; other duplicates are accepted.
5. Add the CHANGELOG line of spec §3.8 item 5.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Documents.Epub"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Documents/Epub/EpubPackage.cs CHANGELOG.md tests/Darkraise.Core.Tests/Documents/Epub/EpubPackageTests.cs
git commit -m "fix(epub): throw EpubParseException for bad books"
```

### Task 6: Jobs timeouts and maintenance intervals

**Files:**
- Modify: `src/Darkraise/Jobs/JobsOptions.cs`
- Modify: `src/Darkraise/Jobs/Server/MaintenanceTask.cs`
- Modify: `src/Darkraise/Jobs/Server/JobExecutor.cs`
- Modify: `CHANGELOG.md`
- Modify: `CLAUDE.md`
- Test: `tests/Darkraise.Core.Tests/Jobs/Server/RenewalProbeStorage.cs`
- Test: `tests/Darkraise.Core.Tests/Jobs/JobsOptionsTests.cs`
- Test: `tests/Darkraise.Core.Tests/Jobs/Server/MaintenanceTaskTests.cs`
- Test: `tests/Darkraise.Core.Tests/Jobs/Server/JobExecutorRenewalTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C5

**Items:** 4, 25, 27

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `T/Jobs/JobsOptionsTests.cs::AbandonedJobTimeout_accepts_only_positive_or_infinite` (unit), theory over `TimeSpan.Zero`, `-1 tick`, `-2 ms`, `TimeSpan.MinValue`: asserts the setter throws `ArgumentOutOfRangeException` with C5's message and the value stays at its previous value; `Timeout.InfiniteTimeSpan`, 1 tick and `TimeSpan.MaxValue` are accepted; fails today because the setter accepts everything.
- `T/Jobs/JobsOptionsTests.cs::Maintenance_intervals_accept_only_usable_values` (unit), theory over both properties × `TimeSpan.Zero`, 1 tick, `-2 ms`, 4,294,967,295 ms: asserts `ArgumentOutOfRangeException` with C5's message and the value unchanged; 1 ms, 4,294,967,294 ms and Infinite are accepted; fails today because the setters accept everything.
- `T/Jobs/Server/MaintenanceTaskTests.cs::An_infinite_timeout_sweeps_nothing` (unit): a `FileJobStorage` on a `ManualClock` holding one `Processing` job claimed an hour ago, `AbandonedJobTimeout = Timeout.InfiniteTimeSpan`, `SweepAbandonedJobsAsync(clock.GetUtcNow().UtcDateTime, default)`, asserts the job is still `Processing` with its claim; fails today because the cutoff lies in the future and the job comes back `Enqueued`.
- `T/Jobs/Server/MaintenanceTaskTests.cs::A_maximal_timeout_calls_no_store_method` (unit): `RenewalProbeStorage` (which gains an `int Calls` counter of every store call) over a `FileJobStorage`, `AbandonedJobTimeout = TimeSpan.MaxValue`, the direct `SweepAbandonedJobsAsync` call returns without an exception and `Calls` is 0; fails today because `now - TimeSpan.MaxValue` throws `ArgumentOutOfRangeException` to the caller.
- `T/Jobs/Server/MaintenanceTaskTests.cs::Infinite_intervals_run_no_maintenance` (unit): a `MaintenanceTask` started with both intervals Infinite on `RenewalProbeStorage` with its `Calls` counter, its token cancelled, `WaitAsync` awaited, asserts zero store calls; pin (A11's Infinite clause), passes before and after.
- Extend `T/Jobs/Server/JobExecutorRenewalTests.cs::No_renewal_runs_when_the_timeout_is_not_positive`, renamed `No_renewal_runs_when_the_timeout_is_infinite`: the case becomes `Timeout.InfiniteTimeSpan`; a body runs once with no `RenewClaimAsync` call (A9). The zero case is removed, since the setter now refuses it.
- `T/Jobs/Server/JobExecutorRenewalTests.cs::A_one_tick_timeout_renews_at_most_every_millisecond` (unit): `AbandonedJobTimeout` of 1 tick, a running body, the `ManualClock` not advanced: asserts no `RenewClaimAsync` call has happened after the body started and yielded, and one happens after a 1 ms advance; fails today because the renewal interval is `TimeSpan.Zero` and renewals run without a clock advance; the test awaits the first renewal with a 5 s `WaitAsync` so a spinning loop fails the assertion rather than hanging.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~JobsOptionsTests|FullyQualifiedName~MaintenanceTaskTests|FullyQualifiedName~JobExecutorRenewalTests"`
Expected: FAIL for the two options theories, `An_infinite_timeout_sweeps_nothing` and `A_maximal_timeout_calls_no_store_method`.

- [ ] **Step 3: Implement**

1. `JobsOptions`: backing fields and range checks per C5 for the three properties; XML names the accepted ranges and, for `AbandonedJobTimeout`, what Infinite gives up (spec §3.4).
2. `MaintenanceTask.SweepAbandonedJobsAsync`: return before any store call when the timeout is Infinite or when `now - DateTime.MinValue < timeout`.
3. `JobExecutor.RunBodyAsync`: skip renewal only for Infinite; renewal interval `Max(AbandonedJobTimeout / 4, 1 ms)`.
4. `CHANGELOG.md`: spec §3.8 items 6 and 7. `CLAUDE.md`, Background Jobs: the timeout and interval rules and what Infinite gives up.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Jobs"`
Expected: PASS; an earlier acceptance test pinning the zero-timeout behaviour, if any, is updated and named in the ledger line.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Jobs/JobsOptions.cs src/Darkraise/Jobs/Server/MaintenanceTask.cs src/Darkraise/Jobs/Server/JobExecutor.cs CHANGELOG.md CLAUDE.md tests/Darkraise.Core.Tests/Jobs/Server/RenewalProbeStorage.cs tests/Darkraise.Core.Tests/Jobs/JobsOptionsTests.cs tests/Darkraise.Core.Tests/Jobs/Server/MaintenanceTaskTests.cs tests/Darkraise.Core.Tests/Jobs/Server/JobExecutorRenewalTests.cs
git commit -m "fix(jobs): validate the timeout and maintenance waits"
```

### Task 7: Delete stops a local body; lost-claim warning

**Files:**
- Modify: `src/Darkraise/Jobs/Client/JobClient.cs`
- Modify: `src/Darkraise/Jobs/Server/JobExecutor.cs`
- Modify: `CHANGELOG.md`
- Test: `tests/Darkraise.Core.Tests/Jobs/Server/RenewalProbeStorage.cs`
- Test: `tests/Darkraise.Core.Tests/Jobs/Server/JobExecutorRenewalTests.cs`

**Interfaces:**
- Consumes: C6
- Produces: none

**Items:** 13, 14

**Depends on:** Task 6

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `T/Jobs/Server/JobExecutorRenewalTests.cs::Deleting_a_running_job_cancels_its_local_body` (unit): the class's `_probe`, `_signal` and `_client`, a body that records its token and waits on it, `_client.DeleteAsync(id)` with no clock advance, asserts the token `IsCancellationRequested` when `DeleteAsync` returns, the logger holds `Job {id} stopped after being deleted` at Information, no warning and no `Job {id} cancelled by request`; fails today because the delete signals nothing.
- `T/Jobs/Server/JobExecutorRenewalTests.cs::A_lost_claim_is_warned_when_the_describing_read_throws` (unit): `RenewalProbeStorage` gains `Func<string, Task>? OnGet`, set after the body started to throw `IOException("disk")`; `OnRenew` returns false; one renewal interval advanced; asserts exactly one warning starting with today's lost-claim text and ending with ` Reading the job to describe it failed: disk`, and no error starting `Job {id} failed`; fails today because the read's exception faults the renewal task and `Job {id} failed` is logged.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~JobExecutorRenewalTests"`
Expected: FAIL for both new tests.

- [ ] **Step 3: Implement**

1. `JobClient.DeleteAsync`: after a successful update from `Processing`, `_cancellationSignal?.TryCancel(jobId)`.
2. `JobExecutor`: when the body ends cancelled and `MarkCancelled` is refused, read the stored record; when it is `Deleted` and this execution's cancellation was requested, log C6's delete line at Information only (not the "cancelled by request" line, not the refusal warning). Every other refusal keeps today's warning.
3. `JobExecutor.WarnAsync`: catch any exception from the describing read, except a cancellation of its token, and log the base message with C6's suffix.
4. `CHANGELOG.md`: spec §3.8 item 8.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Jobs"`
Expected: PASS; acceptance A18 of the jobs epic (`a18_a_deleted_running_job_stays_deleted`) still passes.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Jobs/Client/JobClient.cs src/Darkraise/Jobs/Server/JobExecutor.cs CHANGELOG.md tests/Darkraise.Core.Tests/Jobs/Server/RenewalProbeStorage.cs tests/Darkraise.Core.Tests/Jobs/Server/JobExecutorRenewalTests.cs
git commit -m "fix(jobs): stop a deleted local body at once"
```

### Task 8: Purge files before records; restore message

**Files:**
- Modify: `src/Darkraise/Jobs/Storage/FileJobStorage.cs`
- Modify: `src/Darkraise/Jobs/Storage/DurableJsonFile.cs`
- Modify: `CHANGELOG.md`
- Test: `tests/Darkraise.Core.Tests/Jobs/Storage/FileJobStorageDurabilityTests.cs`
- Test: `tests/Darkraise.Core.Tests/Jobs/Storage/DurableJsonFileTests.cs`

**Interfaces:**
- Consumes: C6
- Produces: none

**Items:** 16, 17

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 3 = 6

- [ ] **Step 1: Write the failing test**

- `T/Jobs/Storage/FileJobStorageDurabilityTests.cs::Purging_deletes_the_corrupted_copies` (unit): a succeeded job past retention whose `history/<id>.json` holds junk, `GetJobHistoryAsync(id)` called (creating `<id>.json.corrupted-<hash>`), a `<id>.json.bak.corrupted-0000000000000000` file written by the test, then `PurgeJobsAsync`; asserts no file in the history directory starts with `<id>.json`; fails today because the copies stay.
- `T/Jobs/Storage/FileJobStorageDurabilityTests.cs::A_failed_history_delete_keeps_the_record` (unit): `FileJobStorage` gains `internal Action<string>? DeleteFileForTest` (default `File.Delete`), set to throw `IOException` for `<id>.json.bak`; purge asserts the record is still returned by `GetJobAsync`, `GetJobHistoryAsync(id)` returns the complete history, `<id>.json` exists, and one warning equals C6's purge-kept line naming `<id>.json.bak`; with the hook cleared, a second purge removes the record and every file; fails today because the record is removed first and `<id>.json` is deleted.
- Extend `T/Jobs/Storage/DurableJsonFileTests.cs::Read_restores_a_missing_file_from_its_backup`, its exact-message assertion: it expects C6's missing-file line (ends `The last change to the file may be lost.`); fails today on the old wording.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~FileJobStorageDurabilityTests"`
Run also: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~DurableJsonFileTests"`
Expected: FAIL for the two new tests and the extended message assertion.

- [ ] **Step 3: Implement**

1. `PurgeJobsAsync`: enumerate the history directory once for `*.corrupted-*` (with their `.tmp` files), group by job id; for each job to purge, delete in the spec's decision 8 order (copies, `<id>.json.tmp`, `<id>.json.bak`, `<id>.json`), stopping at the first failure, a missing file counting as deleted; remove the record only when all are gone, else log C6's purge-kept warning and keep it. `jobs.json` is written once when any record was removed.
2. `DurableJsonFile`: the missing-file restore warning becomes C6's text.
3. `CHANGELOG.md`: spec §3.8 item 9. Update the jobs epic's acceptance A10 assertion on the old wording if it pins it, and name it in the ledger line.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Jobs"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Jobs/Storage/FileJobStorage.cs src/Darkraise/Jobs/Storage/DurableJsonFile.cs CHANGELOG.md tests/Darkraise.Core.Tests/Jobs/Storage/FileJobStorageDurabilityTests.cs tests/Darkraise.Core.Tests/Jobs/Storage/DurableJsonFileTests.cs
git commit -m "fix(jobs): purge history files before the record"
```

### Task 9: JobServer stop and restart after a cancelled start

**Files:**
- Modify: `src/Darkraise/Jobs/Server/JobServer.cs`
- Modify: `CHANGELOG.md`
- Test: `tests/Darkraise.Core.Tests/Jobs/Server/JobServerShutdownTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C8

**Items:** 21

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 3 = 6

- [ ] **Step 1: Write the failing test**

- `T/Jobs/Server/JobServerShutdownTests.cs::Stop_after_a_cancelled_start_token_waits_and_the_server_restarts` (unit): the class's `ManualClock`, `Gates`, `IgnoringJob` and `QuickJob` setup; `StartAsync(cts.Token)`, an `IgnoringJob` started, `cts.Cancel()`, `var stop = server.StopAsync()`; asserts `stop.IsCompleted` is false, then after advancing the clock by `ShutdownTimeout` it completes; then `StartAsync()`, a `QuickJob` enqueued, asserts it starts; fails today because `StopAsync` returns at once and the second start does nothing.
- `T/Jobs/Server/JobServerShutdownTests.cs::Concurrent_stops_share_one_stop` (unit): same setup to `cts.Cancel()`, two `StopAsync()` calls before the clock advance, asserts both complete without an exception after the advance and the logger holds the stop's start line once; fails today because the second call returns at once and the first never waits (assert on the wait as in the first test).
- `T/Jobs/Server/JobServerShutdownTests.cs::Start_during_an_unfinished_stop_throws` (unit): after `cts.Cancel()`, `StartAsync()` before any stop throws `InvalidOperationException` with C8's message; with no start token, a `StopAsync` waiting on the blocked body, `StartAsync()` throws the same; `StartAsync()` on a running server returns a completed task (today's no-op); fails today because `StartAsync` returns a completed task in both cancelled states.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~JobServerShutdownTests"`
Expected: FAIL for the three.

- [ ] **Step 3: Implement**

1. `StopAsync`: return early only when `_cts is null`; the first stop stores its task in a field and every call during the stop returns that task; the stop clears the field before resetting `_starting`.
2. `StartAsync`: when `_starting` is set and the source is cancelled or a stop task is pending, throw C8; when running, keep the no-op.
3. `CHANGELOG.md`: spec §3.8 item 10.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Jobs"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Jobs/Server/JobServer.cs CHANGELOG.md tests/Darkraise.Core.Tests/Jobs/Server/JobServerShutdownTests.cs
git commit -m "fix(jobs): stop and restart after a cancelled start"
```

### Task 10: Container refuses to track after Dispose

**Files:**
- Modify: `src/Darkraise/DependencyInjection/DisposableTracker.cs`
- Modify: `src/Darkraise/DependencyInjection/ServiceContainer.cs`
- Modify: `CHANGELOG.md`
- Test: `tests/Darkraise.Core.Tests/DependencyInjection/ServiceScopeConcurrencyTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C7

**Items:** 15, 26

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 3 = 6

- [ ] **Step 1: Write the failing test**

- `T/DependencyInjection/ServiceScopeConcurrencyTests.cs::A_resolve_past_the_disposed_check_does_not_run_the_factory_again` (unit), theory over scoped (in a scope) and singleton (root container): a disposable service whose factory counts calls and blocks its first call on a `ManualResetEventSlim`; thread A resolves and the test waits until the factory is entered; the scope (or container) is disposed; then the test calls the internal entry past the public disposed check (`((ServiceScope)scope).GetOrCreate(container.GetDescriptor(typeof(T))!, factory)` for the scoped row, the container's internal `ResolveDescriptor` for the singleton row); asserts `ObjectDisposedException` at once (C7's check before the lock, so no deadlock) and the call count is 1; releasing the gate, thread A's resolve throws `ObjectDisposedException` and its instance `IsDisposed`; fails today because the second call runs the factory (count 2) and A's instance is cached undisposed.
- `T/DependencyInjection/ServiceScopeConcurrencyTests.cs::An_instance_tracked_after_the_drain_is_disposed` (unit), theory over scoped, transient and root-container singleton: `BeforeTrackForTest` (C7) disposes the scope (or container) on the first call; the resolve throws `ObjectDisposedException`, the instance `IsDisposed`, and a later resolve throws `ObjectDisposedException`; fails today because the instance is tracked into a drained list and never disposed.
- `T/DependencyInjection/ServiceScopeConcurrencyTests.cs::RegisterInstance_after_Dispose_throws_and_leaves_the_instance` (unit): `RegisterInstance` on a disposed container throws `ObjectDisposedException` and the instance is not disposed; fails today if the registration is accepted (record the actual behaviour in the ledger line; if it already throws, keep the test as a pin).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~ServiceScopeConcurrencyTests"`
Expected: FAIL for the first two (the build fails first on the missing `BeforeTrackForTest`; with only the hook added and no other change, both fail as described).

- [ ] **Step 3: Implement**

1. `DisposableTracker`: a closed flag set by `Drain` under its lock; `TryTrack` per C7.
2. `ServiceScope` and `ServiceContainer`: stop clearing the per-service locks in `Dispose`/`DisposeAsync`; add C7's `_disposed` checks before the lock and inside it before the factory; in the scoped, singleton and transient paths, call `BeforeTrackForTest`, then `TryTrack` before caching; on false dispose the instance (if disposable), skip the cache and throw `ObjectDisposedException`. `RegisterInstance` (both paths) uses `TryTrack` and on false throws without disposing.
3. `CHANGELOG.md`: spec §3.8 item 11.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~DependencyInjection"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/DependencyInjection/DisposableTracker.cs src/Darkraise/DependencyInjection/ServiceContainer.cs CHANGELOG.md tests/Darkraise.Core.Tests/DependencyInjection/ServiceScopeConcurrencyTests.cs
git commit -m "fix(di): refuse to track instances after Dispose"
```

### Task 11: Proxy fetch cap and timeout; 0.0.0.0 providers

**Files:**
- Modify: `src/Darkraise/Net/ProxyProviders/HttpProxyProviderBase.cs`
- Modify: `src/Darkraise/Net/ProxyService.cs`
- Modify: `src/Darkraise/Net/Http/RestClient.cs`
- Modify: `src/Darkraise/Net/Http/RestClientOptions.cs`
- Modify: `CHANGELOG.md`
- Test: `tests/Darkraise.Core.Tests/Net/ProxyProviders/ProxyFetchTests.cs`
- Create: `tests/Darkraise.Core.Tests/Net/ProxyServiceTests.cs`

**Interfaces:**
- Consumes: C6
- Produces: C9

**Items:** 19, 22

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `T/Net/ProxyProviders/ProxyFetchTests.cs::A_body_over_16_MiB_is_a_failed_fetch` (unit): the fake handler serves 16 MiB + 1 bytes of `a`, asserts `FetchStringAsync` returns null; serving exactly 16 MiB returns a string of 16,777,216 characters; fails today because the oversized body is returned.
- `T/Net/ProxyProviders/ProxyFetchTests.cs::A_stalled_body_ends_at_the_client_timeout` (unit): a handler whose response content returns headers and then a stream whose read never completes until cancelled; an `HttpClient` with `Timeout = 200 ms`; asserts `FetchStringAsync` returns null within 10 s; a second call whose caller token is cancelled throws `OperationCanceledException`; fails today only once `ResponseHeadersRead` is used without the linked source — written now, it passes before (the default `GetAsync` buffers under the timeout) and guards the change (A34).
- `T/Net/ProxyServiceTests.cs::A_provider_with_only_zero_hosts_fails` (unit): a fake provider registered in `ProxyProviderRegistry` under a unique name (removed with `ProxyProviderRegistry.Unregister(name)` in `finally`) returning alive with `0.0.0.0:8080` only, a fake `IPinger`, a recording logger; asserts `GetNewProxyAsync()` throws `InvalidOperationException` and the log holds C6's only-`0.0.0.0` line; fails today with `ArgumentOutOfRangeException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~ProxyFetchTests|FullyQualifiedName~ProxyServiceTests"`
Expected: FAIL for `A_body_over_16_MiB_is_a_failed_fetch` and `A_provider_with_only_zero_hosts_fails`; the stalled-body guard passes.

- [ ] **Step 3: Implement**

1. `HttpProxyProviderBase.FetchStringAsync`: a source linked to the caller's token, cancelled after `client.Timeout` unless Infinite; `GetAsync(url, HttpCompletionOption.ResponseHeadersRead, linked)`, `EnsureSuccessStatusCode`, `LoadIntoBufferAsync(MaxFetchBytes, linked)`, `ReadAsStringAsync(linked)`; an `HttpRequestException` (the oversized body included) or a cancellation not from the caller's token returns null.
2. `ProxyService.FetchProxiesAsync`: filter before the count check; an alive provider with no host left logs C6's line and is removed like a failed one.
3. XML of `RestClient.Options` and `RestClientOptions`: the per-request and at-construction options as the spec's decision 8 states (row 19).
4. `CHANGELOG.md`: spec §3.8 items 12 and 13.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Net"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Net/ProxyProviders/HttpProxyProviderBase.cs src/Darkraise/Net/ProxyService.cs src/Darkraise/Net/Http/RestClient.cs src/Darkraise/Net/Http/RestClientOptions.cs CHANGELOG.md tests/Darkraise.Core.Tests/Net/ProxyProviders/ProxyFetchTests.cs tests/Darkraise.Core.Tests/Net/ProxyServiceTests.cs
git commit -m "fix(net): cap and time the proxy list fetch"
```

### Task 12: Settings load warning names the refused saves

**Files:**
- Modify: `src/Darkraise/Settings/SettingsStore.cs`
- Test: `tests/Darkraise.Core.Tests/Settings/SettingsStoreDurabilityTests.cs`

**Interfaces:**
- Consumes: C6
- Produces: none

**Items:** 18

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `T/Settings/SettingsStoreDurabilityTests.cs::A_file_that_cannot_be_read_is_never_replaced`**

- Its exact-warning assertion (line 600) expects C6's settings line instead of `Settings file unreadable ({SettingsPath}); using defaults.`; fails today on the old wording.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~SettingsStoreDurabilityTests"`
Expected: FAIL for the extended test.

- [ ] **Step 3: Implement**

1. In `SettingsStore`'s first-read failure branch, the warning becomes C6's text; behaviour is unchanged (settings A32). Update the settings epic's acceptance test if it pins the old wording, and name it in the ledger line.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Settings"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Settings/SettingsStore.cs tests/Darkraise.Core.Tests/Settings/SettingsStoreDurabilityTests.cs
git commit -m "fix(settings): say that saves are refused"
```

### Task 13: Documentation rows and registers

**Files:**
- Modify: `CHANGELOG.md`
- Modify: `CLAUDE.md`
- Modify: `src/Darkraise/Text/TextEncryptor.cs`
- Modify: `src/Darkraise/Net/Http/Retry/RetryOptions.cs`
- Modify: `docs/dforge/registers/2026-12-08-game-format-project-defects.md`
- Modify: `docs/dforge/registers/2026-12-07-text-document-defects.md`
- Modify: `docs/dforge/registers/2026-12-06-jobs-reliability.md`
- Modify: `docs/dforge/registers/2026-12-07-settings-di-utility-defects.md`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 8, 9, 11, 12, 20

**Depends on:** Task 3, Task 6, Task 7, Task 10

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: No new test, because the task changes prose no script reads (CHANGELOG, CLAUDE.md, XML remarks, registers); the build checks the XML is well formed and `tools/warnings.sh core` that it adds no warning**

- [ ] **Step 2: Write the text**

1. `CHANGELOG.md` Unreleased: row 9's three lines (`EpubArchive` opens with `FileShare.Read`, disposes a refused stream and names its argument in `ArgumentNullException`; `HtmlNodeExtensions.Remove` takes an attribute off its element; XPath `name()` and `local-name()` return an attribute's name); row 11's residual (a version-2 value under a wrong key can reach the CBC path of `DecryptUnauthenticated`/`MigrateUnauthenticated` and rarely decode to text); row 17's consequence (a restore from `jobs.json.bak` can run a completed job again or drop an acknowledged enqueue); row 20 (a custom `RetryOptions.ShouldRetry` is consulted for non-idempotent requests only on a 429).
2. XML remarks: `TextEncryptor.DecryptUnauthenticated` and `MigrateUnauthenticated` (row 11); `RetryOptions.ShouldRetry` gains a summary and remarks (row 20).
3. `CLAUDE.md`: Background Jobs, the sentence "A body that never returns ... while the process lives" corrected to say a server restarted in the same process may run an abandoned body again; Job cancellation, "its late outcome is refused" corrected to "refused once the sweep has re-enqueued it" (row 12); `DeleteAsync` stops a local body at once, while a body on another server or one that ignores its token can still overlap a `RequeueAsync` (row 13's second half); Corrupt files, the restore consequence (row 17).
4. Registers: game register row 13 gains "and one game-written `ZL02` file, if any exists" with the spec's row 8 reasoning (A29); text register row 9's raw-text part, jobs register row 14 and settings register row 9 record their closure by this epic, naming the spec (A37), through `bash /root/.claude-game.quangtc94/plugins/cache/darkraise/dforge/5.10.0/scripts/register set`.

- [ ] **Step 3: Check**

Run: `timeout 900 tools/warnings.sh core`, then `bash /root/.claude-game.quangtc94/plugins/cache/darkraise/dforge/5.10.0/scripts/register check <file>` for each of the four registers listed under Files
Expected: no warning added by this task; `register: 0 errors` for each register touched.

- [ ] **Step 4: Commit**

```bash
git add CHANGELOG.md CLAUDE.md src/Darkraise/Text/TextEncryptor.cs src/Darkraise/Net/Http/Retry/RetryOptions.cs
git add -f docs/dforge/registers/2026-12-08-game-format-project-defects.md docs/dforge/registers/2026-12-07-text-document-defects.md docs/dforge/registers/2026-12-06-jobs-reliability.md docs/dforge/registers/2026-12-07-settings-di-utility-defects.md
git commit -m "docs: record the M2 merge-review rulings"
```

### Task 14: Whole-suite verification

**Files:**
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: none
- Produces: none

**Depends on:** Task 1, Task 2, Task 3, Task 4, Task 5, Task 6, Task 7, Task 8, Task 9, Task 10, Task 11, Task 12, Task 13

**Evaluation:** files 0 - spec 2 - coupling 1 - risk 0 = 3

- [ ] **Step 1: No new test, because the task adds no behaviour; the whole-suite run of every existing test catches interactions between tasks (for example Task 3's raw-text buffer breaking Task 2's byte-identical output, or Task 10's tracker change failing an earlier epic's acceptance test)**

- [ ] **Step 2: Run the whole suite and the checks**

Run: `timeout 3000 tools/test.sh --project core --exclude-trait Category=Corpus`, then `timeout 900 tools/warnings.sh core`, then `python3 -m unittest discover -s tools/tests -v`, then `export OUT=$(mktemp -d -p /root/tmp)` (create `/root/tmp` first: `/tmp` is a small shared tmpfs) and the NativeAOT publish and run of `darkraise-core-tests` as `CLAUDE.md` gives it, under the memory cap (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64 -o "$OUT" -m:2 --disable-build-servers`, then `"$OUT/darkraise-core-tests" --not-trait Category=Timing --minimum-expected-tests 5140`; delete `$OUT` afterwards).
Expected: every suite passes; no warning added; the NativeAOT publish has no trim or AOT warning and its run passes. A failure in a class no task touched is compared with `master` and reported, not fixed.

- [ ] **Step 3: Check the CHANGELOG against spec §3.8**

Read `CHANGELOG.md` Unreleased: the thirteen behaviour lines of spec §3.8 and the corrected 1,024-level line are present (A28); add any missing line.

- [ ] **Step 4: Commit**

```bash
git add CHANGELOG.md
git commit -m "docs(changelog): complete the M2 review lines"
```

Skip the commit when Step 3 changed nothing.
