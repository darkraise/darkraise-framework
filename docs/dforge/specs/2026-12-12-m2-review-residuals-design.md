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

**Depth:** full — risk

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
   - **Row 43 is wider than the row says.** `HtmlTreeBuilder.Build` stops at the end-of-file token without
     processing it, so every input that ends before the body starts gets no `body`: the empty string, whitespace, a
     lone doctype or comment, and head-only content such as `<title>x</title>`. The fix runs the HTML standard's
     end-of-file steps for the modes before the body (§3.3). `HtmlParser.Parse(null)` keeps returning an empty
     `HtmlDocument`, because null is not input.
   - **Row 36 holds the state lock for the whole start.** `StartAsync` never awaits, so building and publishing
     the workers, the poller, the scheduler and the maintenance loops under `_stateGate` costs a concurrent
     `StopAsync` only the wait for a synchronous start. The `"Job server is already running."` throw, which no path
     reaches (a second start returns at the `_starting` check, the no-op the previous epic kept), is removed (§3.4).
   - **Row 41 is fixed like its unit-test twin.** `MaintenanceTaskTests` already pairs a 1 ms control run that
     must call the store with a 200 ms Infinite run that must not; a11 takes the same shape (§3.5). No test can
     tell Infinite from a finite delay longer than the test runs, because the loops wait with `Task.Delay` on the
     wall clock, so that case stays covered by the option's own tests (`JobsOptionsTests`).
   - **Row 35 drops the two assertions that cannot fail** (§3.5). Each test keeps the assertion after
     `WaitForArmedAsync(2)`, which can.

## 1. Purpose

The m2-merge-review-fixes epic merged into local `master` on 2026-12-12 with fourteen findings from its own task
reviews still open. Eight were ruled out or handed on (Decisions 2). This epic fixes the other six: three real
defects in public behaviour (an `EpubWriter` method that always throws for one enum value, EPUB 3 legacy metas lost
on re-save, documents without a body), one thread race in `JobServer`, and two tests that cannot fail as written.

## 2. Scope

| Row | Area | Change |
|---|---|---|
| 31 | `Darkraise.Documents.Epub` | `EpubWriter.AddFile` media-type overload; `Other` refused with a clear message |
| 42 | `Darkraise.Documents.Epub.Format` | `OpfReader` and `OpfWriter` keep a meta's `content` form |
| 43 | `Darkraise.Text.Html.Parsing` | `HtmlTreeBuilder.Build` processes the end-of-file token before the body |
| 36 | `Darkraise.Jobs.Server` | `JobServer.StartAsync` builds and publishes under `_stateGate`; dead throw removed |
| 41 | `tests/Darkraise.Core.Tests` | acceptance test a11 can fail |
| 35 | `tests/Darkraise.Core.Tests/Jobs/Server` | two assertions that cannot fail removed |

Out of scope: the other rows of the register, `EpubWriter.AddFile(string, string, …)` for arbitrary media types
(text callers encode first), end-of-file handling in table, select, frameset and template modes (their documents
already hold a `body` or a `frameset`), and the wall-clock delays of `MaintenanceTask`.

## 3. Design

### 3.1 `EpubWriter.AddFile` with a media type (row 31)

`EpubWriter.AddFile(string, byte[], EpubContentType)` reads `ContentType.ContentTypeToMimeType[type]`, which has no
entry for `EpubContentType.Other`, so the call throws `KeyNotFoundException` and the switch branch that files
`Other` resources never runs (`src/Darkraise/Documents/Epub/EpubWriter.cs`, `AddFile`).

- **New overload** `public void AddFile(string filename, byte[] content, string mediaType)`. `filename` and
  `content` are checked as the existing overload checks them. `mediaType` must be a `type/subtype` string: not
  null, not empty, exactly one `/` with at least one character on each side, and no whitespace or control
  character; anything else throws `ArgumentException` (`ArgumentNullException` for null) naming `mediaType`,
  before the writer changes. The file's `ContentType` is the enum value `ContentType.MimeTypeToContentType` gives
  for the media type (ordinal comparison), else `Other`; its `MimeType`, and the manifest item's `media-type`, are
  the given string. It is filed into the resource list its `ContentType` selects, by the same switch as the
  existing overload, and gets a manifest item as the existing overload gives one.
- **The `EpubContentType` overloads refuse `Other`.** `AddFile(string, byte[], EpubContentType.Other)` and
  `AddFile(string, string, EpubContentType.Other)` throw `ArgumentException` naming `type`, whose message says that
  `Other` has no media type and names `AddFile(string, byte[], string)`. Nothing is added.
- Both overloads share one private method that files the resource and adds the manifest item, so the two paths
  cannot drift.

### 3.2 EPUB metas in the `name`/`content` form (row 42)

`OpfReader` reads `OpfMetadataMeta.Text` from the `content` attribute in an EPUB 2 package and from the element body
in an EPUB 3 package; `OpfWriter` writes it the same way. An EPUB 3 package may still carry the EPUB 2 form
`<meta name="cover" content="cover-id"/>`, which EPUB 3 keeps for reading systems that predate it. For such a
package `OpfDocument.FindCoverPath` finds no cover meta text and falls back to the manifest's `cover-image` property
alone, `EpubPackage`'s legacy `fixed-layout` check sees no `true`, and a re-save writes `<meta name="cover"/>`
with no `content`, losing the value.

- **Reader** (`src/Darkraise/Documents/Epub/Format/Readers/OpfReader.cs`): `Text` is the `content` attribute's
  value when the element has one, in either version; otherwise the element body in EPUB 3 and null in EPUB 2.
- **Writer** (`src/Darkraise/Documents/Epub/Format/Writers/OpfWriter.cs`): in EPUB 3, a meta whose `Name` is set
  and whose `Property` is null or empty is written with `Text` in a `content` attribute (omitted when `Text` is
  null), as EPUB 2 writes every meta; any other EPUB 3 meta keeps the body form. EPUB 2 output is unchanged.
- `OpfMetadataMeta` keeps its public shape.

### 3.3 End of file before the body (row 43)

`HtmlTreeBuilder.Build` (`src/Darkraise/Text/Html/Parsing/HtmlTreeBuilder.cs`) breaks out of its loop at the
`EndOfFile` token and never dispatches it, so the "anything else" steps of the modes before the body, which insert
the implied `html`, `head` and `body` elements, never run for input that ends in those modes.

At the end-of-file token, `Build` now:

1. in the `Text` mode (an unclosed `title`, `textarea`, `style`, `script` and the like), pops the current element
   and returns to the original mode, as the standard's "text" mode does at end of file;
2. then, while the mode is `Initial`, `BeforeHtml`, `BeforeHead`, `InHead`, `InHeadNoscript` or `AfterHead`,
   dispatches the token once, so each mode's existing "anything else" branch inserts what it implies and
   reprocesses it in the next mode, until `AfterHead` inserts the `body` and the mode becomes `InBody`, where
   `ProcessInBody` ignores the token;
3. then stops parsing as today.

So `Parse("")` gives `<html><head></head><body></body></html>`, a doctype or a comment keeps its place before the
`html` element, `<title>x</title>` stays in the `head`, and `<title>x` gives a `body` that is a child of `html`, not
of the `title`. An input whose tokens already reached the body, a table, a select or a frameset is not changed.
`BuildFragment` already seeds `html` and `body` and is not changed.

### 3.4 `JobServer.StartAsync` under the state lock (row 36)

`StartAsync` (`src/Darkraise/Jobs/Server/JobServer.cs`) sets `_starting` under `_stateGate`, then reads the
registry, assigns `_cts` and builds `_workers`, the poller, the scheduler and the maintenance task with the lock
released. A `StopAsync` on another thread inside that window either sees `_cts` null and returns a completed task
while the start goes on to leave the server running, or sees `_cts` set, cancels it and reads a `_workers` array
whose slots are still null, so `worker.WaitAsync()` throws `NullReferenceException` out of the stop.

- The whole start, from the existing checks to the last loop started, runs inside one `lock (_stateGate)`. The
  checks are unchanged: a stop in progress or a cancelled start token throws `InvalidOperationException`, and a
  started server returns `Task.CompletedTask`.
- `_starting` becomes true only after every field is assigned and every loop has started, so a registry read or an
  executor constructor that throws leaves nothing published and no `_starting` to reset; the `catch` that reset it
  goes away.
- The unreachable `if (IsRunning) throw new InvalidOperationException("Job server is already running.")` is
  removed.
- `StopAsync`, `StopCoreAsync`, `Dispose` and `DisposeAsync` are unchanged: they take `_stateGate`, so a stop
  called during a start waits for the start to return, then stops what it published.
- Test seam: an `internal Action? StartingForTest`, invoked inside the lock after the checks and before the first
  field is assigned, as the container's `BeforeTrackForTest` is.

### 3.5 Tests that cannot fail (rows 41 and 35)

- **a11** (`tests/Darkraise.Core.Tests/m2-merge-review-fixes.acceptance.cs`,
  `a11_maintenance_with_both_intervals_infinite_calls_no_store_method`): first a control `MaintenanceTask` at a
  1 ms interval over a second `RenewalProbeStorage` runs until it records a store call (bounded at 30 s), then the
  Infinite task runs for 200 ms of wall-clock time before it is cancelled, and `probe.Calls` must be 0. The control
  run proves the probe counts calls, so the test fails if Infinite reaches the loops as a short delay.
- **`JobServerShutdownTests`**: the `Assert.False(stop.IsCompleted)` directly after `StopAsync` in
  `Stop_after_a_cancelled_start_token_waits_and_the_server_restarts`, and the one after `Assert.Same(first, second)`
  in `Concurrent_stops_share_one_stop`, are removed. `StopCoreAsync` yields before any work, so both hold whatever
  the stop does; the later assertions, after `WaitForArmedAsync(2)`, are the ones that check the wait.

### 3.6 Documentation

`CHANGELOG.md` Unreleased gets one line for each behaviour change: the `AddFile` media-type overload and the
`ArgumentException` for `Other` (§3.1); EPUB 3 `name`/`content` metas read and kept (§3.2); `html`, `head` and `body`
for input that ends before the body (§3.3); a `StopAsync` during a `StartAsync` waits for it and stops the server
(§3.4).

## Acceptance

A1. [test, high] `EpubWriter.AddFile("audio/track.mp3", bytes, "audio/mpeg")` adds a manifest item whose `media-type` is `audio/mpeg`, and the written package, opened again with `EpubReader`, lists that file with the same bytes and media type.
A2. [test, high] `AddFile("styles/extra.css", bytes, "text/css")` files the resource as `EpubContentType.Css`, among the book's CSS resources, with `text/css` in the manifest.
A3. [test, neg, high] `AddFile(name, bytes, EpubContentType.Other)` and `AddFile(name, text, EpubContentType.Other)` throw `ArgumentException` whose message names `AddFile(string, byte[], string)`, never `KeyNotFoundException`, and the written package gains no file or manifest item.
A4. [test, neg, high] `AddFile` with a null media type throws `ArgumentNullException`; with `""`, `"   "`, `"audio"`, `"audio/"`, `"/mpeg"`, `"audio/mp/eg"` or `"audio/ mpeg"` it throws `ArgumentException` naming `mediaType`; the written package gains no file or manifest item.
A5. [test, high] An EPUB 3 package whose only cover marker is `<meta name="cover" content="img"/>`, naming a manifest image without the `cover-image` property, opens with `EpubReader` with `CoverImage` equal to that image's bytes, and `EpubPackageProbe.ReadCoverAsync` returns the same bytes.
A6. [test, high] An EPUB 3 package with `<meta name="fixed-layout" content="true"/>` and no `rendition:layout` property opens as an `EpubPackage` whose `RenditionLayout` is `pre-paginated`.
A7. [test, neg, high] Reading such an EPUB 3 package, passing the book to `new EpubWriter(book)` and writing it again keeps `<meta name="cover" content="img"/>` with its `content` attribute and no element body, and an EPUB 3 `<meta property="dcterms:modified">` value is still read from and written to the element body.
A8. [test, high] `HtmlParser.Parse` of `""`, `"   "`, `"<!DOCTYPE html>"`, `"<!-- c -->"`, `"<title>x</title>"` and `"<head></head>"` each gives a document whose `html` element holds a `head` and then a `body`, with a non-null `Body`; the doctype and the comment come before `html`, and the `title` is in the `head`.
A9. [test, high] `HtmlParser.Parse("<title>x")` gives a `body` whose parent is the `html` element, and a `title` in the `head` holding the text `x`.
A10. [test, neg, high] Inputs whose tokens reach the body or a frameset before the end are parsed as before: `"<p>a</p>"` and `"<table><tr><td>a"` keep the markup they serialise to on `master` at `96d436663` (the test pins that markup), `"<frameset></frameset>"` gives no `body`, and `HtmlParser.Parse((string)null!)` still gives a document with no child nodes.
A11. [test, high] A `StopAsync` called on another thread while `StartAsync` is between its checks and its return does not complete before `StartAsync` returns; after both, the stop has completed without an exception and `IsRunning` is false.
A12. [test, neg, high] A `StartAsync` whose registry read throws publishes nothing (`IsRunning` false, a `StopAsync` returns a completed task) and a later `StartAsync` starts the server.
A13. [test, high] A second `StartAsync` on a running server returns a completed task, throws nothing and leaves the server running on its first workers.
A14. [test, neg, high] Acceptance test a11 fails when `MaintenanceTask` replaces an Infinite interval with a 1 ms delay, and passes as the code stands.

## Riskiest assumption

Holding `_stateGate` for the whole of `StartAsync` cannot deadlock: nothing the start calls waits on another thread
that wants that lock. Evidence, 2026-12-12: `rg -n "_stateGate" src/Darkraise/Jobs/Server/*.cs` finds it only in
`JobServer.cs`; `JobWorker.Start`, `ScheduledJobPoller.Start` and `RecurringJobScheduler.Start` only assign the task
their `RunAsync` returns, and `MaintenanceTask.Start` assigns a `Task.WhenAll` of its loops, so their synchronous
prefixes run on the starting thread and never block on another; `ReadRegistry` resolves `JobRegistry` from a new
scope, and the container's disposal drains its tracker under its own lock and disposes outside it
(`DisposableTracker.Drain`), so a container disposal that stops this server takes `_stateGate` while holding no
container lock. `Monitor` is re-entrant, so a job body that runs synchronously inside a worker's first step and
calls `StopAsync` on the same thread enters the lock rather than blocking.
