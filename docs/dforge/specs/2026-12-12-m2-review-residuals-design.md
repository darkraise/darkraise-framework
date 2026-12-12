# M2 merge-review residuals — design

**Written 2026-12-12.** Framework improvement programme, epic M2 #7
(`docs/dforge/registers/2026-12-06-m2-framework-improvement-core-defects.md` row 7; programme spec
`docs/dforge/specs/2026-12-06-framework-improvement-design.md` R64 and R66). darkraise-framework branch
`feat/framework-m2-review-residuals` in `../darkraise-framework-improvement`, cut from `master` at `96d436663` after
`python3 tools/gates/start_gate.py --start` printed `start gate: ready (0 changed paths)`. Requirement register:
`docs/dforge/registers/2026-12-09-m2-merge-review.md`, rows 31, 35, 36, 41, 42 and 43 (the open rows the
m2-merge-review-fixes epic's reviews raised; rows 30, 32 to 34 and 37 to 40 were ruled on 2026-12-12 and are not
in this epic).

**Execution strategy:** sequential — inline execution

**Depth:** full — risk, interface

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-12).

1. **Process.** Offered: fast mode, fast mode for the session, the full dforge flow. Answer: **"Full dforge flow
   (Recommended)"**. `Process: architectural, depth full — risk, interface`: a start/stop race in `JobServer`
   (row 36) and a new public `EpubWriter.AddFile` overload (row 31).
2. **Rulings on the register's open rows.** Offered: accept the declines of rows 30, 32, 33, 34, 37 and 38 and the
   handoffs of row 40 (to `../darkraise-framework-ef`) and row 39 (to the imaging programme if it does not
   reproduce); or fix some declined rows too. Answer: **"Accept all"**. Row 39 did not reproduce in three filtered
   runs on 2026-12-12, so it went to the imaging programme. The rulings are recorded in the register's Note cells.
3. **Row 31, an `Other` file in `EpubWriter`.** Offered: a media-type overload; refuse `Other`; write
   `application/octet-stream`. Answer: **"Add a media-type overload (Recommended)"**. As offered: a new public
   `AddFile(string filename, byte[] content, string mediaType)` adds a file of any media type, and the
   `EpubContentType` overloads refuse `Other` with an `ArgumentException` that names the new overload (§3.1).
4. **Ruled without asking** (design choices made while writing this spec; each is open to the spec review):
   - **Row 42 is decided by the meta's form, not the package version.** A `<meta>` that carries a `content`
     attribute reads its value from that attribute in an EPUB 2 or an EPUB 3 package; one without reads its body in
     EPUB 3 and nothing in EPUB 2, as today. The writer writes a meta that has a `Name` and no `Property` in the
     `name`/`content` form in both versions, and every other EPUB 3 meta in the body form. No public member is added
     (§3.2).
   - **An EPUB 3 cover comes from the `cover-image` property first** (critic finding). Once the legacy meta is read,
     it would otherwise outrank the property, changing the cover of a package whose meta and property disagree. In
     EPUB 3 the property wins and the meta is the fallback; EPUB 2 keeps the meta first. Removing a cover removes the
     manifest item the cover was read from (§3.2).
   - **Row 43 is wider than the row says.** `HtmlTreeBuilder.Build` stops at the end-of-file token without
     processing it, so every input that ends before the body starts gets no `body`: the empty string, whitespace, a
     lone doctype or comment, and head-only content such as `<title>x</title>`. The fix runs the HTML standard's
     end-of-file steps for the modes before the body (§3.3). `HtmlParser.Parse(null)` keeps returning an empty
     `HtmlDocument`, because null is not input.
   - **Row 36 publishes under the state lock and runs no loop code inside it** (critic's one change). Every field
     is assigned inside `_stateGate`, and each loop's `Start` begins its `RunAsync` on the thread pool, so no storage
     call, scheduler step or job body runs on the starting thread while it holds the lock. The
     `"Job server is already running."` throw, which no path reaches (a second start returns at the `_starting`
     check, the no-op the previous epic kept), is removed (§3.4).
   - **The start and dispose race is closed in the same change** (critic finding). It is the same class as row 36:
     a start that passes the disposed check while a disposal's stop runs restarts a disposed server. The disposed
     flag is read and set under `_stateGate` (§3.4).
   - **Media types are matched ignoring ASCII case and carry no parameters** (Fable ruling). The writer files
     `Text/CSS` as CSS but writes it as given; a media type with `;` is refused. The reader's lookup stays ordinal
     (`EpubPackage.cs`), so a file added as `Text/CSS` reads back among the other resources (§3.1).
   - **The writer files every media type the library knows** (critic finding). `Dtbook`, `Oeb1Document` and
     `Oeb1Css`, which the writer's switch refused with `InvalidOperationException`, are filed under `Other`, as the
     reader files them; `DtbookNcx` is refused with `ArgumentException`, because `Write` generates the NCX (§3.1).
   - **Row 41 is fixed like its unit-test twin.** `MaintenanceTaskTests` already pairs a 1 ms control run that
     must call the store with a 200 ms Infinite run that must not; a11 takes the same shape (§3.5). No test can
     tell Infinite from a finite delay longer than the test runs, because the loops wait with `Task.Delay` on the
     wall clock, so that case stays covered by the option's own tests (`JobsOptionsTests`).
   - **Row 35 moves or drops the assertions that cannot fail** (§3.5).

5. **Where job bodies run** (Fable left this to the owner). Offered: `Task.Run`, stated in the spec and the
   CHANGELOG; `await Task.Yield()` first, keeping the caller's context. Answer: **"Task.Run, state it
   (Recommended)"**. Job bodies and loop continuations run on the thread pool, not on the thread that called
   `StartAsync` (§3.4, §3.6).
6. **Spec review**, 2026-12-12. Answer: **"Approve, run unattended"**.

Early CI: none

Worktree: in-place

Finish: keep

(`CLAUDE.md`, Standing Rules: at the end of a plan, commit locally and keep the branch, with no merge and no push
unless told.)

## 1. Purpose

The m2-merge-review-fixes epic merged into local `master` on 2026-12-12 with fourteen findings from its own task
reviews still open. Eight were ruled out or handed on (Decisions 2). This epic fixes the other six: three real
defects in public behaviour (an `EpubWriter` method that always throws for one enum value, EPUB 3 legacy metas lost
on re-save, documents without a body), one thread race in `JobServer`, and two tests that cannot fail as written;
and, from the architecture critic, the start and dispose race beside row 36, the media types the writer refuses
beside row 31, and the cover precedence that row 42 would otherwise change.

## 2. Scope

| Row | Area | Change |
|---|---|---|
| 31 | `Darkraise.Documents.Epub` | `EpubWriter.AddFile` media-type overload; `Other` and `DtbookNcx` refused with a clear message; `Dtbook`, `Oeb1Document`, `Oeb1Css` filed under `Other` |
| 42 | `Darkraise.Documents.Epub.Format` | `OpfReader` and `OpfWriter` keep a meta's `content` form; EPUB 3 cover precedence; cover removal by the item read |
| 43 | `Darkraise.Text.Html.Parsing` | `HtmlTreeBuilder.Build` processes the end-of-file token before the body |
| 36 | `Darkraise.Jobs.Server` | `JobServer` start publishes under `_stateGate`; loops start on the thread pool; disposed flag under the lock; dead throw removed |
| 41 | `tests/Darkraise.Core.Tests` | acceptance test a11 can fail |
| 35 | `tests/Darkraise.Core.Tests/Jobs/Server` | assertions that cannot fail moved or removed |

Out of scope: the other rows of the register, `EpubWriter.AddFile(string, string, …)` for arbitrary media types
(text callers encode first), media-type parameters (`;`), end-of-file handling in the table, select, frameset and
template insertion modes, an id or path that `SetCover` would duplicate when another manifest item, including the
one a stale `cover` meta names, already has it, and the wall-clock delays of `MaintenanceTask`.

## 3. Design

### 3.1 `EpubWriter.AddFile` with a media type (row 31)

`EpubWriter.AddFile(string, byte[], EpubContentType)` reads `ContentType.ContentTypeToMimeType[type]`, which has no
entry for `EpubContentType.Other`, so the call throws `KeyNotFoundException` and the switch branch that files
`Other` resources never runs (`src/Darkraise/Documents/Epub/EpubWriter.cs`, `AddFile`). The same switch throws
`InvalidOperationException("Unsupported file type")` for `Dtbook`, `DtbookNcx`, `Oeb1Document` and `Oeb1Css`, which
`ContentType` maps and `EpubPackage` files under `Other` when it reads them.

- **New overload** `public void AddFile(string filename, byte[] content, string mediaType)`. `filename` and
  `content` are checked as the existing overload checks them. `mediaType` must be a `type/subtype` string: not
  null, not empty, exactly one `/` with at least one character on each side, and no whitespace, control character
  or `;`; anything else throws `ArgumentException` (`ArgumentNullException` for null) naming `mediaType`, before
  the writer changes. The file's `ContentType` is the enum value `ContentType.MimeTypeToContentType` gives for the
  media type, compared ignoring ASCII case, else `Other`; its `MimeType`, and the manifest item's `media-type`, are
  the given string as written.
- **Filing, shared by every overload** through one private method that files the resource and adds the manifest
  item, so the paths cannot drift: CSS, fonts and images as today; `Xml`, `Xhtml11`, `Other`, `Dtbook`,
  `Oeb1Document` and `Oeb1Css` into the book's other resources. `DtbookNcx` throws `ArgumentException` (naming
  `mediaType` or `type`) saying that the writer generates the NCX; nothing is added.
- **The `EpubContentType` overloads refuse `Other`.** `AddFile(string, byte[], EpubContentType.Other)` and
  `AddFile(string, string, EpubContentType.Other)` throw `ArgumentException` naming `type`, whose message says that
  `Other` has no media type and names `AddFile(string, byte[], string)`. Nothing is added.
- **An undefined `EpubContentType`** (for example `(EpubContentType)0`) throws `ArgumentOutOfRangeException` naming
  `type` from the shared method's default branch, before any media-type lookup.

### 3.2 EPUB metas in the `name`/`content` form (row 42)

`OpfReader` reads `OpfMetadataMeta.Text` from the `content` attribute in an EPUB 2 package and from the element body
in an EPUB 3 package; `OpfWriter` writes it the same way. An EPUB 3 package may still carry the EPUB 2 form
`<meta name="cover" content="cover-id"/>`, which EPUB 3 keeps for reading systems that predate it. For such a
package `OpfDocument.FindCoverPath` finds no cover meta text and falls back to the manifest's `cover-image` property
alone, `EpubPackage`'s legacy `fixed-layout` check sees no `true`, a re-save writes `<meta name="cover"/>` with no
`content`, losing the value, and `RemoveCover` calls `DeleteCoverItem("")`, which removes no manifest item, so the
next `SetCover` can add a second item with the id `cover-image`.

- **Reader** (`src/Darkraise/Documents/Epub/Format/Readers/OpfReader.cs`): `Text` is the `content` attribute's
  value when the element has one, in either version; otherwise the element body in EPUB 3 and null in EPUB 2.
- **Writer** (`src/Darkraise/Documents/Epub/Format/Writers/OpfWriter.cs`): in EPUB 3, a meta whose `Name` is set
  and whose `Property` is null or empty is written with `Text` in a `content` attribute (omitted when `Text` is
  null), as EPUB 2 writes every meta; any other EPUB 3 meta keeps the body form. EPUB 2 output is unchanged.
- **Cover precedence** (`src/Darkraise/Documents/Epub/Format/OpfDocument.cs`, `FindCoverPath`): in EPUB 3 the
  manifest item with the `cover-image` property, else the item the `cover` meta names; in EPUB 2 the meta's item,
  else the property's item, as today. `EpubPackage` and `EpubPackageProbe` both read the cover through it.
- **Cover removal** (`FindAndRemoveCover`): removes the manifest item whose `Href` is the path `FindCoverPath`
  returned and the `cover` meta, whichever item the meta names. An item the meta names that is not the cover stays
  in the manifest as an ordinary resource.
- An EPUB 3 meta that has a `property` attribute, a `content` attribute and a body (only a non-conforming package
  has all three) now reads the attribute, and a re-save writes it in the body form, dropping the old body.
- `OpfMetadataMeta` keeps its public shape.

### 3.3 End of file before the body (row 43)

`HtmlTreeBuilder.Build` (`src/Darkraise/Text/Html/Parsing/HtmlTreeBuilder.cs`) breaks out of its loop at the
`EndOfFile` token and never dispatches it, so the "anything else" steps of the modes before the body, which insert
the implied `html`, `head` and `body` elements, never run for input that ends in those modes.

At the end-of-file token, `Build` now:

1. in the `Text` mode (an unclosed `title`, `textarea`, `style`, `script` and the like), pops the current element
   and returns to the original mode, as the standard's "text" mode does at end of file;
2. in the `InHead` mode, pops every element above the `head` element (an unclosed `template` in the head), so the
   mode's own end-of-file step pops the `head` itself; in the `AfterHead` mode, pops every element above the root
   `html` element (a `template` the head-content branch left open); `InHeadNoscript` gets no pre-pop, because its
   own step pops the `noscript` and the `InHead` step then pops the `head`;
3. then, if the mode is `Initial`, `BeforeHtml`, `BeforeHead`, `InHead`, `InHeadNoscript` or `AfterHead`,
   dispatches the token once (no loop: each mode's existing "anything else" branch inserts what it implies and
   reprocesses the token in the next mode itself), until `AfterHead` inserts the `body` and the mode becomes
   `InBody`, where `ProcessInBody` ignores the token;
4. then stops parsing as today.

So `Parse("")` gives `<html><head></head><body></body></html>`, a doctype keeps its place before the `html`
element, a leading comment stays the first child of `html`, where the builder puts it today (the Initial and
BeforeHtml modes have no comment branch, and adding one would move the leading comment of every document), and
`<title>x</title>` stays in the `head`; `<title>x`, `<head><template>`, `<head><noscript>` and
`<head></head><template>` each give a `body` that is a child of `html`. An input whose tokens already reached the body, a table, a select or a frameset is not changed.
`BuildFragment` already seeds `html` and `body` and is not changed. The existing test
`Parse_EmptyString_ReturnsEmptyDocument` (`tests/Darkraise.Core.Tests/Text/Html/HtmlParserTests.cs`) is renamed
and rewritten to check the new tree.

### 3.4 `JobServer` start, stop and dispose under the state lock (row 36)

`StartAsync` (`src/Darkraise/Jobs/Server/JobServer.cs`) sets `_starting` under `_stateGate`, then reads the
registry, assigns `_cts` and builds `_workers`, the poller, the scheduler and the maintenance task with the lock
released. A `StopAsync` on another thread inside that window either sees `_cts` null and returns a completed task
while the start goes on to leave the server running, or sees `_cts` set, cancels it and reads a `_workers` array
whose slots are still null, so `worker.WaitAsync()` throws `NullReferenceException` out of the stop. Separately,
`StartAsync` checks `_disposed` before it takes the lock, and `Dispose` and `DisposeAsync` set `_disposed` only after
their stop has finished, so a start that passes the check while a disposal stops the server starts it again.

- **One lock for the start.** `StartAsync` runs inside one `lock (_stateGate)` from its checks to its return. Its
  checks are, in order: disposed throws `ObjectDisposedException`; a stop in progress or a cancelled start token
  throws `InvalidOperationException` as today; a started server (`_starting`) returns `Task.CompletedTask`.
- **The registry read and the executor come first.** They are built before anything is assigned; a throw there
  leaves every field as it was and `_starting` false.
- **Then the server is published, and undone on failure.** `_starting` is set to true, then `_cts`, `_abandonCts`,
  the workers, the scan task, the poller, the scheduler and the maintenance task are assigned and started, and the
  start line is logged, inside a `try`. A throw there (a logger is a user type) copies `_cts` and `_abandonCts` to
  locals, clears every field the start assigned and sets `_starting` back to false inside the lock, then cancels
  both sources after leaving it (a cancel runs continuations inline, so it never runs under the lock, as the
  stop's cancel does not) and rethrows, so no loop is left that a later `StopAsync` cannot reach.
- **No loop code runs under the lock.** `JobWorker.Start`, `ScheduledJobPoller.Start`, `RecurringJobScheduler.Start`
  and `MaintenanceTask.Start` assign `Task.Run(() => RunAsync(...), CancellationToken.None)` (the maintenance task a
  `Task.WhenAll` of its two loops, each started that way) instead of calling `RunAsync` on the caller's thread, so
  no `IJobStorage` call, recurring step or job body runs on the starting thread. Their `WaitAsync` methods are
  unchanged. A consequence: job bodies and loop continuations no longer run on the thread that called
  `StartAsync` (a UI thread's synchronization context included), but on the thread pool.
- **Dispose under the lock.** `Dispose` and `DisposeAsync` read and set `_disposed` inside `lock (_stateGate)` before
  they stop, then always call the stop (a second dispose joins the stop in progress, or returns at once when the
  server is already stopped), so a start that takes the lock afterwards throws
  `ObjectDisposedException`. A stop that throws inside a dispose leaves the server disposed; `Dispose`'s existing
  best-effort cancel stays.
- The unreachable `if (IsRunning) throw new InvalidOperationException("Job server is already running.")` and the
  `catch` that reset `_starting` are removed.
- `StopAsync` and `StopCoreAsync` are unchanged: they take `_stateGate`, so a stop called during a start waits for
  the start to return, then stops what it published.
- **Test seams**, as the container's `BeforeTrackForTest` is: `internal Action? StartingForTest`, invoked inside the
  lock after the registry read and the executor are built, immediately before `_starting = true` and the first
  field assignment: inside the lock in the new order, outside it in any order that assigns the fields after
  releasing the lock. A11's test starts `StopAsync` from the seam on a dedicated thread and waits, bounded at 1 s,
  until the stop task has completed or that thread's `ThreadState` includes
  `WaitSleepJoin`, then asserts that the stop task has not completed; before this change the stop completes at
  once, so the assertion fails. A12's late failure uses a logger whose start line throws.

### 3.5 Tests that cannot fail (rows 41 and 35)

- **a11** (`tests/Darkraise.Core.Tests/m2-merge-review-fixes.acceptance.cs`,
  `a11_maintenance_with_both_intervals_infinite_calls_no_store_method`): first a control `MaintenanceTask` at a
  1 ms interval over a second `RenewalProbeStorage` runs until it records a store call (bounded at 30 s), then the
  Infinite task runs for 200 ms of wall-clock time before it is cancelled, and `probe.Calls` must be 0. The control
  run proves the probe counts calls, so the test fails if Infinite reaches the loops as a short delay.
- **`JobServerShutdownTests`**: in `Stop_after_a_cancelled_start_token_waits_and_the_server_restarts` the
  `Assert.False(stop.IsCompleted)` directly after `StopAsync` is removed, because the one after
  `WaitForArmedAsync(2)` checks the wait. In `Concurrent_stops_share_one_stop` the `Assert.False(first.IsCompleted)`
  after `Assert.Same(first, second)` moves to just after `WaitForArmedAsync(2)`, where it can fail. `StopCoreAsync`
  yields before any work, so the assertions in their old places hold whatever the stop does.

### 3.6 Documentation

`CHANGELOG.md` Unreleased gets one line for each behaviour change: the `AddFile` media-type overload, the
`ArgumentException` for `Other` and `DtbookNcx`, and `Dtbook`, `Oeb1Document` and `Oeb1Css` accepted (§3.1); EPUB 3
`name`/`content` metas read and kept, and an EPUB 3 cover read from the `cover-image` property first (§3.2); `html`,
`head` and `body` for input that ends before the body (§3.3); a `StopAsync` during a `StartAsync` waits for it and
stops the server, a start after a dispose has begun throws `ObjectDisposedException`, and the server's loops start
on the thread pool, so job bodies no longer run on the thread that called `StartAsync` (§3.4).

### 3.7 Verification

The §3.4 task runs `tools/test.sh --project core Jobs`; the §3.3 task runs the `Text.Html`, `Documents`, `Crawling`
and `Net` filters, because a parsed document without a `body` may be pinned by tests built from variables that a
text search cannot find; the §3.1 and §3.2 tasks run `Documents`. The epic ends on the full core suite.

## Acceptance

A1. [test, high] `EpubWriter.AddFile("audio/track.mp3", bytes, "audio/mpeg")` adds a manifest item whose `media-type` is `audio/mpeg`, and the written package, opened again with `EpubReader`, lists that file with the same bytes and media type.
A2. [test, high] `AddFile("styles/extra.css", bytes, "text/css")` and `AddFile("styles/upper.css", bytes, "Text/CSS")` file both resources as `EpubContentType.Css`, observed on `book.Resources.Css` of the book passed to `new EpubWriter(book)` and on the written OPF, whose `media-type` attributes hold the strings as given.
A3. [test, neg, high] `AddFile(name, bytes, EpubContentType.Other)` and `AddFile(name, text, EpubContentType.Other)` throw `ArgumentException` whose message names `AddFile(string, byte[], string)`, never `KeyNotFoundException`, and the written package gains no file or manifest item.
A4. [test, neg, high] `AddFile` with a null media type throws `ArgumentNullException`; with `""`, `"   "`, `"audio"`, `"audio/"`, `"/mpeg"`, `"audio/mp/eg"`, `"audio/ mpeg"` or `"text/html;charset=utf-8"` it throws `ArgumentException` naming `mediaType`; the written package gains no file or manifest item.
A5. [test, high] An EPUB 3 package whose only cover marker is `<meta name="cover" content="img"/>`, naming a manifest image without the `cover-image` property, opens with `EpubReader` with `CoverImage` equal to that image's bytes, and `EpubPackageProbe.ReadCoverAsync` returns the same bytes.
A6. [test, high] An EPUB 3 package with `<meta name="fixed-layout" content="true"/>` and no `rendition:layout` property opens as an `EpubPackage` whose `RenditionLayout` is `pre-paginated`.
A7. [test, neg, high] Reading the package of A5, passing the book to `new EpubWriter(book)` and writing it again keeps `<meta name="cover" content="img"/>` with its `content` attribute and no element body, and an EPUB 3 `<meta property="dcterms:modified">` value is still read from and written to the element body.
A8. [test, high] `HtmlParser.Parse` of `""`, `"   "`, `"<!DOCTYPE html>"`, `"<!-- c -->"`, `"<title>x</title>"` and `"<head></head>"` each gives a document whose `html` element holds a `head` and then a `body`, with a non-null `Body`; the doctype comes before `html`, the comment is the first child of `html` before the `head`, and the `title` is in the `head`.
A9. [test, high] `HtmlParser.Parse` of `"<title>x"`, `"<head><template>"`, `"<head><noscript>"` and `"<head></head><template>"` each gives a `body` whose parent is the `html` element; the first has a `title` in the `head` holding the text `x`, the second and fourth a `template` in the `head`, the third a `noscript` in the `head`.
A10. [test, neg, high] Inputs whose tokens reach the body or a frameset before the end are parsed as before: `"<p>a</p>"` and `"<table><tr><td>a"` keep the markup they serialise to on `master` at `96d436663` (the test pins that markup), `"<frameset></frameset>"` gives no `body`, and `HtmlParser.Parse((string)null!)` still gives a document with no child nodes.
A11. [test, high] A `StopAsync` called on another thread while `StartAsync` is between its checks and its return does not complete before `StartAsync` returns; after both, the stop has completed without an exception and `IsRunning` is false.
A12. [test, neg, high] A `StartAsync` that throws, from its registry read or from its logged start line after the loops were started, leaves the server unpublished (`IsRunning` false, a `StopAsync` returns a completed task, and a job enqueued afterwards does not run until a later `StartAsync`, which runs it once).
A13. [test, high] A second `StartAsync` on a running server returns a completed task, throws nothing, logs the start line once, and a job enqueued afterwards runs once.
A14. [test, neg, high] Acceptance test a11 fails when `MaintenanceTask` replaces an Infinite interval with a 1 ms delay, and passes as the code stands; shown by a temporary edit mapping Infinite to 1 ms in both loops of `MaintenanceTask`, reverted after the red run, with a11's control half as the standing evidence.
A15. [test, neg, high] The A11 test fails when `StartAsync` assigns its fields after releasing `_stateGate` (the pre-change order), and passes as the code stands; shown by adding the seam and the A11 test to the pre-change `StartAsync` and seeing it fail before §3.4's edit.
A16. [test, neg, high] A `StartAsync` called while a `Dispose` or `DisposeAsync` is waiting for its stop throws `ObjectDisposedException` and leaves `IsRunning` false once the disposal ends, and a second `DisposeAsync` made while the first waits for its stop does not complete before that stop ends.
A17. [test, neg, high] With an `IJobStorage` whose `FetchNextJobAsync` blocks the calling thread until released, `StartAsync` returns before the release, and a `StopAsync` called before the release returns its task without blocking; that task completes after the release and `IsRunning` is false.
A18. [test, high] `AddFile` with `application/x-dtbook+xml`, `text/x-oeb1-document` or `text/x-oeb1-css`, or with the matching `EpubContentType`, files the resource among the book's other resources with that media type; `application/x-dtbncx+xml` or `EpubContentType.DtbookNcx` throws `ArgumentException` saying the writer generates the NCX, and adds nothing.
A19. [test, neg, high] In an EPUB 3 package whose `cover` meta names image A (whose id is not `cover-image` and whose path is not `cover.<ext>`) while the `cover-image` property is on image B, `CoverImage` is B; `RemoveCover` then `SetCover` with new bytes and `Write` give a package that `EpubReader` opens, whose manifest ids are unique, whose `CoverImage` is the new bytes, and which still holds A.
A20. [demo, high] In `JobServerShutdownTests`, `Stop_after_a_cancelled_start_token_waits_and_the_server_restarts` and `Concurrent_stops_share_one_stop` each assert that the stop has not completed only after `WaitForArmedAsync(2)`, no `Assert.False(...IsCompleted)` directly follows a `StopAsync` call, and the class passes.
A21. [demo, high] `CHANGELOG.md` Unreleased holds the lines §3.6 lists.

## Riskiest assumption

Holding `_stateGate` for the whole of `StartAsync` cannot deadlock: nothing the start runs while holding it waits on
another thread that wants that lock. Evidence, 2026-12-12: `rg -n "_stateGate" src/Darkraise/Jobs/Server/*.cs` finds
it only in `JobServer.cs`; with each loop's `RunAsync` started through `Task.Run` (§3.4), the starting thread runs
only the registry read, the executor constructor, object construction, `Task.Run` calls and one log line;
`ReadRegistry` resolves `JobRegistry` from a new scope, and the container's disposal drains its tracker under its own
lock and disposes outside it (`DisposableTracker.Drain`), so a container disposal that stops this server takes
`_stateGate` while holding no container lock. The residue is user code that still runs under the lock, a user `ISimpleLogger` sink or a user
`IServiceScopeFactory` (on the public-constructor path `ReadRegistry` calls `CreateScope`), that blocks on a thread
which then calls `StartAsync`, `StopAsync` or `Dispose` on the same server; A17 pins that storage and job code stay
off the lock.

## Critic findings

Architecture critic, 2026-12-12 (`.dforge/critic-2026-12-12-m2-review-residuals-design-report.md`): 0 Blocker,
0 High, 6 Medium, 4 Nit; every one taken into the design.

- [Medium] The lock covered storage code and possibly job bodies — fixed: loops start through `Task.Run` (§3.4,
  A17).
- [Medium] A11 did not say how the stop is forced into the window — fixed: the seam's dedicated thread and the
  `WaitSleepJoin` wait (§3.4), and A15 proves the test fails on the old order.
- [Medium] `_starting` set last could orphan loops after a late throw — fixed: `_starting` is set before publishing
  and a failed publish is undone (§3.4, A12).
- [Medium] The start and dispose race — fixed: the disposed flag under the lock (§3.4, A16).
- [Medium] The new overload threw `InvalidOperationException` for four known media types — fixed: three filed under
  `Other`, the NCX refused (§3.1, A18).
- [Medium] The legacy cover meta would outrank the EPUB 3 property — fixed: property first in EPUB 3, removal by the
  item read (§3.2, A19).
- [Nit] `Concurrent_stops_share_one_stop` would lose its only wait check — fixed: the assertion moves (§3.5).
- [Nit] A `template` in the head put the `body` in the `head` — fixed: step 2 of §3.3, A9.
- [Nit] Media-type case and parameters — fixed: case-insensitive filing, `;` refused (§3.1, A2, A4).
- [Nit] `Parse_EmptyString_ReturnsEmptyDocument` would misname its check — fixed: renamed and rewritten (§3.3).

## Review rulings

Fable spec review, round 1, 2026-12-12 (`.dforge/spec-review-2026-12-12-m2-review-residuals-design-1-report.md`):
22 rulings, 1 undecided (asked at the spec review), 0 open.

- A8 and §3.3: a leading comment stays the first child of `html`, as today; no comment branch is added to Initial or BeforeHtml.
- §3.3 step 2: InHead pops above `head`, AfterHead pops above `html`, InHeadNoscript gets no pre-pop; A9 adds `<head><noscript>` and `<head></head><template>`.
- §3.4 seam: after the registry read and executor, immediately before `_starting = true`, so A15 fails every time on the old order.
- §3.4 dispose: a second dispose joins the stop in progress; A16 adds the second `DisposeAsync` wait.
- Row 35: A20 added; §3.6: A21 added.
- §3.4 undo: fields cleared under the lock, sources cancelled after leaving it.
- A17: second clause reworded so it can fail.
- A12 and A13: reworded to observable outcomes.
- A14 and A15: each says how its red run is shown.
- §3.3 step 3: one dispatch, no loop.
- Decision 4: case-insensitive filing and refused `;` listed; the reader's lookup stays ordinal; A2 observed on the writer's book and the written OPF.
- §3.1: an undefined `EpubContentType` throws `ArgumentOutOfRangeException`.
- A19: image A has another id and path; out of scope widened to ids and paths `SetCover` would duplicate.
- §3.2: the property-plus-content-plus-body case stated; A7 names the package of A5.
- Riskiest assumption: a user `IServiceScopeFactory` added to the residue.
- Depth line: `full — risk, interface`.
- A11 test: the `WaitSleepJoin` wait bounded at 1 s.
- §3.7: the plan's per-task test filters and the full core suite at the end.
- Decisions 1 to 3, the critic answers and register coverage confirmed.
