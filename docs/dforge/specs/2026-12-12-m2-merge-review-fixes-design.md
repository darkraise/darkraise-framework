# M2 merge-review fixes — design

**Written 2026-12-12.** Framework improvement programme, epic M2 #6
(`docs/dforge/registers/2026-12-06-m2-framework-improvement-core-defects.md` row 6; programme spec
`docs/dforge/specs/2026-12-06-framework-improvement-design.md` R64 to R68). darkraise-framework branch
`feat/framework-m2-review-fixes` in `../darkraise-framework-improvement`, cut from `master` at `1d069b0ee` after
`python3 tools/gates/start_gate.py --start` printed `start gate: ready (0 changed paths)`. Requirement register:
`docs/dforge/registers/2026-12-09-m2-merge-review.md`, rows 1 to 22, and rows 25 to 27 added by this spec.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-12).

1. **Process.** The handoff asked for this epic's spec through the full dforge flow, so fast mode was not offered.
   `Process: architectural, depth full — interface, risk`: public behaviour of `JobsOptions`, `HtmlWriter`,
   `EpubReader`, `EpubPackage.Open`, `ZipArchiveExt`, `IJobClient.DeleteAsync`, `JobServer.StartAsync` and the
   service container changes; jobs double runs, a scope race and history files are risks.
2. **Scope.** Offered: the 22 rows plus three adjacent items; the 22 rows only; the do-less option, rows 1 to 5 only
   and the rest to M15. Answer: **"22 rows + adjacent (Recommended)"**. The adjacent items are jobs register row 14
   (the sweep throws for `TimeSpan.MaxValue`), settings register row 9 (an instance a scope builds after `Dispose`
   is never disposed) and a hot loop when `AbandonedJobSweepInterval` is zero or negative. They become rows 25 to 27
   of the merge-review register (§2).
3. **Row 4, the abandoned-job timeout.** Offered: positive or `Timeout.InfiniteTimeSpan`; positive only. Answer:
   **"Positive or Infinite (Recommended)"**. As offered: the setter throws `ArgumentOutOfRangeException` for zero and
   every other negative value; Infinite means jobs are never swept and never renewed; a value whose cutoff would
   underflow sweeps nothing instead of throwing (§3.4).
4. **Row 5, raw text set through the DOM.** Offered: refuse the element's own end tag; escape `xmp` again; rule as
   intended. Answer: **"Refuse own end tag (Recommended)"**. As offered: every serialisation path but `ToString()`
   throws `HtmlDomException` for an `xmp`, `script` or `style` element whose text contains its own end tag, and
   `ToString()` writes the refused content escaped (decision 8; Fable ruling); parsed
   documents are unchanged; the raw-text part of text register row 9 closes, its comment part stays deferred (§3.2).
5. **Row 6, nesting depth in `HtmlWriter`.** Offered: an iterative writer with no cap; keep the cap and throw an
   `HtmlException`; rule as intended. Answer: **"Iterative writer (Recommended)"** (§3.2).
6. **Rows 8, 11 and 18, behaviour an earlier epic chose.** Offered as one multiple choice, each row ruled by design
   with a small change or given a code fix. Answer: **"Row 8 by design, Row 11 by design, Row 18 by design"**.
   As offered: row 8 records that no framework path reads a game-written `ZL02` block through `Zlib.UnpackZL` and
   widens the open owner check (game register row 13) to one game `ZL02` file, if any exists; row 11 keeps the legacy
   CBC fallback and documents the residual; row 18 keeps "every save refused for the run" and rewords the load
   warning to say so (§3.7, §3.8).
7. **Row 12, a restarted server running an abandoned body again.** Offered: correct the documentation; remember the
   bodies still running and keep renewing them after a restart. Answer: **"Correct the documentation
   (Recommended)"** (§3.8).
8. **Ruled without asking** (design choices made while writing this spec; each is open to the spec review):
   - **Row 1 numbers each tree at most twice per evaluation** (Fable ruling, replacing the critic-round design).
     `XPathDocumentOrder` keeps its per-evaluation cache. A number is a pair (the tree's first-met index, the
     position). The first `Sort` that meets a tree numbers the subtree of its nodes' lowest common ancestor; a later
     `Sort` holding a node of that tree with no number numbers the whole tree from its root. A `Sort` whose nodes all
     have numbers walks no ancestor, and the walk that finds a common ancestor stops at the first ancestor already
     visited in that `Sort`. All numbers of one tree always come from one pass, so they are consistent, and trees keep
     first-met order (§3.1). A cache shared across evaluations would go stale when the DOM changes.
   - **Row 2 reads its own output unbounded.** `EpubWriter.MakeCopy` reads back the bytes it has just written, so it
     passes unlimited `EpubPackageOptions`, as `EpubReader` did before M2. No public overload is added.
   - **Row 3 caps XML depth at load.** `ZipArchiveExt.LoadXDocumentWithoutDtd`, which loads the container, OPF, nav
     and NCX documents, checks the element depth while reading (`XmlReader.Depth`, iterative) and throws
     `EpubParseException` above 256. Every recursive reader after it (`LoadChaptersFromNav`, `LoadChaptersFromNcx`,
     `NcxReader.ReadNavPoint`, the `XElement.Value` reads of `NavReader`, `OpfReader` and the nav title) then sees at
     most 256 levels, which is about 125 table-of-contents levels in a nav; real books nest a few. Capping the three
     recursive walkers instead would miss the BCL's recursive `Value` (critic, Medium). Not an `EpubPackageOptions`
     member (YAGNI).
   - **Row 7 wraps at the package boundary.** Options are validated before the wrapped region, so their
     `ArgumentOutOfRangeException` stays unwrapped. Around `new ZipArchive(...)` only `InvalidDataException` is
     wrapped, so an unreadable stream's `ArgumentException` stays a caller error. Elsewhere the `EpubPackage`
     constructor and `Materialize` turn `InvalidDataException`, `XmlException`, `FormatException`,
     `OverflowException`, `ArgumentException` and `InvalidOperationException` into `EpubParseException` with the
     original as `InnerException`, except `ObjectDisposedException`, which passes unwrapped. Two manifest items with one href are refused only
     where a lookup is ambiguous (an HTML item in the reading order, the cover image), so a book that declares a font
     or style sheet twice still reads. `EpubArchive`'s own contract (`InvalidDataException`) is unchanged.
   - **The two maintenance intervals take the timeout's rule** (row 27). `MaintenanceInterval` loops on
     `Task.Delay` exactly as `AbandonedJobSweepInterval` does, so both setters accept 1 ms to 4,294,967,294 ms or
     `Timeout.InfiniteTimeSpan` (the loop never runs), as `ShutdownTimeout` does; a positive value under 1 ms is
     refused like zero, since `Task.Delay` would not wait for it (Fable ruling). `AbandonedJobTimeout` keeps the
     owner's range (any positive value), and `JobExecutor` floors its renewal interval at 1 ms.
   - **Row 13 signals the local body.** `JobClient.DeleteAsync` calls `IJobCancellationSignal.TryCancel` after a
     successful delete of a `Processing` job, as `CancelAsync` does. A body on another server still stops at its next
     renewal, as documented. When the executor's `MarkCancelled` is then refused because the stored record is
     `Deleted` and this execution's cancellation was requested, it logs only `Job <id> stopped after being deleted` at
     Information, neither the refusal warning nor "cancelled by request"; the warning stays for every other refusal.
   - **Row 15 and 26 close at the tracker.** `Dispose` never takes a per-service lock, so a re-check of `_disposed`
     under that lock cannot close the window before tracking (critic Blocker). `DisposableTracker.Drain` marks the
     tracker closed under its own lock, and a new `TryTrack` returns false once it is closed. Every path that tracks
     an instance — scoped, singleton and transient, in a scope and in the root container — tracks it before caching
     it; on false the instance is disposed (if disposable), not cached, and `ObjectDisposedException` is thrown. The
     per-service locks are no longer cleared, and the `_disposed` check before the factory stays as a shortcut. The two
     `RegisterInstance` paths use `TryTrack` too, and on false throw `ObjectDisposedException` without disposing the
     instance, which the caller still owns (Fable ruling).
   - **Row 16 purges files before the record.** A job's files are deleted in this order, stopping at the first
     failure: the copies (`<id>.json.corrupted-*`, `<id>.json.bak.corrupted-*` and their `.tmp` files), then
     `<id>.json.tmp`, `<id>.json.bak`, and `<id>.json` last; a file already missing counts as deleted. The record is
     removed only when all are gone; otherwise it stays with its complete history file, one warning names the job
     and the file, and the next purge tries again. A purged job's history can then never come back from a `.bak`. The
     `.corrupted-*` copies are found by one enumeration of the history directory per purge, grouped by job id.
   - **Row 17 corrects the message too.** The warning for a missing `jobs.json` restored from its backup says that
     the last change may be lost, instead of "Nothing acknowledged is lost", which is wrong after a manual delete.
   - **Row 19's options half is documentation.** `PooledConnectionLifetime` is a `SocketsHttpHandler` setting fixed
     when the handler is built. The XML of `RestClient.Options` states that `Authenticator`, `BaseUrl` and, for a
     request body built by `WithJsonBody`, `JsonSerializerOptions` and `TypeInfoResolver` are read on every request,
     and every other option, those two for response bodies included, when the client is constructed (Fable ruling).
     The proxy fetch gets a 16 MiB cap, an internal constant: it sends with `HttpCompletionOption.ResponseHeadersRead`
     and buffers with `LoadIntoBufferAsync(cap)` (a default `GetAsync` has buffered the whole body before any cap
     applies); a larger body is a failed fetch (null), as an `HttpRequestException` is today. Because
     `ResponseHeadersRead` takes the body out of the client's timeout, the whole fetch runs under a source linked to
     the caller's token and cancelled after `client.Timeout` (none when Infinite); its expiry returns null through
     the existing filter, and a cancellation of the caller's token still throws (Fable ruling).
   - **Row 22 filters before counting.** A provider whose list holds only `0.0.0.0` hosts is a failed provider,
     logged as having returned only `0.0.0.0` hosts.
   - **Row 21 gives stop its own state.** The first `StopAsync` keeps its task in a field and every concurrent call
     returns that task until the stop has finished, so two stops never both run (critic, Medium). `StartAsync`
     throws `InvalidOperationException` whenever the server's source is cancelled and the stop has not finished —
     the start token was cancelled, or a `StopAsync` is still waiting — instead of doing nothing; a second
     `StartAsync` on a running server stays the no-op it is today. The stop clears its task field before it resets
     `_starting`, so a `StopAsync` after a restart never receives the old task (Fable ruling).
   - **Raw text is checked as written** (row 5). The check runs over the whole serialised content of a `script`,
     `style` or `xmp` element, whatever its children (adjacent text nodes, a comment, a nested element), not over
     one text node (critic, High). `ToString()` never throws: where the check would refuse, it writes that element's
     content escaped, so a debugger or a log line can still show the node. A carriage return also ends raw text in
     the tokenizer (`HtmlTokenizer.cs:1633`), so it joins the characters after the name (Fable ruling). A node
     written on its own under a raw-text parent (`text.OuterHtml`, `HtmlWriter.Write(node)`) is checked over what that
     call writes.
   - **Row 6 caps the indentation width, not the depth.** With `Indent = true`, a node deeper than 1,024 levels is
     indented as level 1,024, so indented output stays linear in size. No existing output changes, because the old
     writer threw above 1,024 (Fable ruling).
   - **Early CI: none.** `CLAUDE.md` records the owner's rule of 2026-11-29, "CI runs once per epic, pushed at its
     end". Every change is in the portable core, which the Linux push run tests on xUnit and on `darkraise-core-tests`
     under the JIT and NativeAOT; Windows and macOS run in the merge gates' dispatch.

Finish: keep

Worktree: in-place

`Finish` follows `CLAUDE.md` ("End of a plan or phase: commit locally, keep the branch, no merge and no push unless
told"); `Worktree` follows "one worktree per project": this worktree is the programme's own.

## 1. Context

The whole-branch review of the M2 stack (2026-12-09) left 24 findings. Rows 23 and 24 moved to M15 by owner ruling
on 2026-12-12. This epic resolves rows 1 to 22 and three adjacent items. Each row was re-read against `master` at
`1d069b0ee` on 2026-12-12; the findings hold as stated except where §2 says otherwise.

## 2. Rows and their disposition

| Row | Area | Disposition | Section |
|---|---|---|---|
| 1 | XPath document order cost | fix | 3.1 |
| 2 | `EpubWriter.MakeCopy` limits | fix | 3.3 |
| 3 | EPUB TOC recursion (also `NcxReader`) | fix | 3.3 |
| 4 | Non-positive `AbandonedJobTimeout` | fix | 3.4 |
| 5 | Raw text with its own end tag | fix | 3.2 |
| 6 | `HtmlWriter` depth cap | fix | 3.2 |
| 7 | Exceptions escaping `EpubReader.Read` (nine paths, not three) | fix | 3.3 |
| 8 | `ZL02` size byte order | ruled by design | 3.8 |
| 9 | CHANGELOG gaps (EPUB archive, attribute `Remove`, XPath names) | documentation | 3.8 |
| 10 | Default EPUB size limits unpinned | test | 3.3 |
| 11 | `TextEncryptor` legacy fallback | ruled by design | 3.8 |
| 12 | `CLAUDE.md` on abandoned jobs | documentation | 3.8 |
| 13 | `DeleteAsync` does not stop the local body | fix | 3.4 |
| 14 | Lost-claim warning lost when its read throws | fix | 3.4 |
| 15 | Scope (and root container) dispose race | fix | 3.5 |
| 16 | History-file leftovers | fix | 3.4 |
| 17 | Backup restore consequence | documentation and message | 3.4, 3.8 |
| 18 | `SettingsStore` first-read failure | ruled by design, message | 3.7 |
| 19 | `RestClient` options read once; proxy fetch unbounded | documentation; fix | 3.6 |
| 20 | CHANGELOG on `ShouldRetry` for POST and PATCH | documentation | 3.8 |
| 21 | Cancelled `StartAsync` token breaks stop and restart | fix | 3.4 |
| 22 | `ProxyService` all-`0.0.0.0` provider | fix | 3.6 |
| 25 | Jobs register row 14: sweep throws for `TimeSpan.MaxValue` | fix | 3.4 |
| 26 | Settings register row 9: instance built after scope `Dispose` never disposed | fix | 3.5 |
| 27 | Zero or negative maintenance intervals loop hot | fix | 3.4 |

Row 8 holds only for a direct caller of `Zlib.UnpackZL`: `PkgEntryExtractor` reads `ZlibChunkStream` chunks with
`chunkHeaderSize: 8` and never reads their size, and `DatFileLoader` passes `UnpackZL` only what `DatCryptor` accepted, which requires the `ZL01` signature. Row 5's
behaviour is what the WHATWG fragment-serialisation algorithm prescribes; the defect is the injection it allows.
Row 11's fallback is text epic ruling 6 (one legacy value in 256 starts with the version byte and must stay readable).

## 3. Design

### 3.1 XPath document order (row 1)

`XPathDocumentOrder` keeps one cache per evaluation, as today, numbering each tree at most twice per evaluation as
decision 8 states. `Sort` finds the lowest common ancestor of its nodes (an attribute counts as its owner element)
only when one of them has no number, stopping each ancestor walk at the first ancestor already visited in that call.
Numbering is iterative, attributes after their element. `LocationPath` and `UnionExpression` keep calling `Sort`;
results are unchanged. Two internal cumulative counters, `NumberedNodes` (numbering operations) and `AncestorSteps`,
are the tests' observation; the core test assembly already sees internals (`InternalsVisibleTo darkraise-core-tests`).

### 3.2 HTML serialisation (rows 5 and 6)

**Iterative writer.** `HtmlWriter` walks elements with an explicit stack of frames (element, phase: open tag written,
children in progress, close tag due), carrying the depth for indentation and the raw-text flag. `MaxDepth` and its
`InvalidOperationException` go. Output is byte-identical for every existing serialisation test, indentation
included. The xmldoc of `HtmlNode.OuterHtml`/`InnerHtml` and `HtmlDocument`'s serialisation members, and the CHANGELOG
line on the 1,024-level throw, are corrected; `HtmlTextModelTests.Nesting_deeper_than_the_limit_throws` becomes a test
that deep documents are written.

**Raw text with its own end tag.** The children of an element written verbatim (`script`, `style`, `xmp`) are
serialised to a buffer first. The writer searches that buffer for `</` followed by the element's name,
case-insensitively, followed by tab, line feed, form feed, carriage return, space, `/` or `>` — the sequence that
ends raw text in the tokenizer — and throws `HtmlDomException` naming the element if it is found; otherwise the buffer is written. The
search therefore sees adjacent text nodes, a comment child and a nested element of the same name as the tokenizer
would. The parser never produces such content, so parsed documents serialise as before; `</scriptx` in script text is
still written. Every path of `HtmlSerialisationPaths.All` except `ToString()` throws; `ToString()` writes the refused
element's content escaped instead, and the xmldoc of `HtmlElement.ToString()` and `HtmlDocument.ToString()` says so.
A node written on its own under a raw-text parent is checked over what that call writes. With `Indent = true` the
indentation width stops at level 1,024 (decision 8). `HtmlSerialisationPaths` gains cases with several children,
since it asserts one text child today. CHANGELOG: one line under Unreleased.

### 3.3 EPUB (rows 2, 3, 7 and 10)

- `EpubWriter.MakeCopy` reads with unlimited options (`int.MaxValue`, `long.MaxValue`, `double.MaxValue`), which
  validation accepts.
- `ZipArchiveExt.LoadXDocumentWithoutDtd` refuses an element depth above 256 with `EpubParseException`, as decision 8
  states.
- Package boundary wrapping and the duplicate-href rule as decision 8 states.
- Tests pin the default `MaxEntryBytes` (64 MiB) and `MaxExpandedBytes` (512 MiB): the default options refuse one
  entry of 64 MiB + 1 byte for its size and accept 64 MiB under a raised ratio limit; the 512 MiB total is pinned by
  value, since writing it is too slow for the suite.

### 3.4 Jobs (rows 4, 13, 14, 16, 17, 21, 25 and 27)

- **`AbandonedJobTimeout`**: setter as decision 3. `MaintenanceTask.SweepAbandonedJobsAsync` returns before calling
  the store for Infinite and whenever `now - timeout` would underflow, so nothing is re-enqueued and nothing is
  logged (row 25); no store sees a cutoff of `DateTime.MinValue`. `JobExecutor.RunBodyAsync` skips renewal only for
  Infinite. `JobExecutorRenewalTests.No_renewal_runs_when_the_timeout_is_not_positive` changes to the Infinite case.
  The XML of `AbandonedJobTimeout` and `CLAUDE.md` say what Infinite gives up: it must be set on every server
  sharing a store (a finite server's sweep re-runs an Infinite server's bodies), a delete or cancel on another
  server no longer stops a body, and a lost claim is not detected.
- **Intervals** (row 27): `MaintenanceInterval` and `AbandonedJobSweepInterval` validate as decision 8 states;
  `JobExecutor` floors the renewal interval (`AbandonedJobTimeout / 4`) at 1 ms.
- **`DeleteAsync`** (row 13): signals the local body, and the executor logs the delete at Information only, as
  decision 8 states. A body on another server, or one that ignores its token, can still overlap a `RequeueAsync`;
  `CLAUDE.md` says so.
- **`WarnAsync`** (row 14): the read that describes a lost claim is caught; the base message is logged whatever the
  read does, with the read's error appended.
- **Purge** (row 16): in decision 8's order. `DeleteHistoryFile` takes the job's copies from the purge's one
  enumeration and reports the first file it could not delete. An internal file-delete seam on `FileJobStorage` lets a test make one delete fail.
- **Backup restore** (row 17): the missing-file warning's wording as decision 8 states.
- **`StopAsync`** (row 21): returns early only when the server never started (`_cts is null`), so after the
  `StartAsync` token is cancelled it still waits for workers up to `ShutdownTimeout`, cancels the renewal and resets
  `_starting`; a later `StartAsync` starts the server. Concurrent stops share the first stop's task, and a start while
  the source is cancelled and the stop unfinished throws, as decision 8 states. `IsRunning` is unchanged.

### 3.5 Dependency injection (rows 15 and 26)

As decision 8 states: `DisposableTracker` gains a closed state set by `Drain` and a `TryTrack` that fails once
closed; scoped, singleton and transient instances, in a scope and in the root container, are tracked before they are
cached, and a refused instance is disposed, not cached, and answered with `ObjectDisposedException`. The per-service
locks are no longer cleared on `Dispose`/`DisposeAsync`. Instances tracked before `Dispose` are disposed by the drain
as today. The two `RegisterInstance` paths use `TryTrack` without disposing a refused instance. An internal seam lets a test
drain the tracker between the factory's return and the track.

### 3.6 Net (rows 19 and 22)

- `HttpProxyProviderBase.FetchStringAsync` sends with `HttpCompletionOption.ResponseHeadersRead`, buffers at most
  16 MiB with `LoadIntoBufferAsync` and returns null above it; the whole fetch is bounded by `client.Timeout` through
  a linked source (decision 8). The XML of `RestClient.Options` and
  `RestClientOptions` states which options are read at construction (decision 8).
- `ProxyService.FetchProxiesAsync` filters `0.0.0.0` hosts before the count check; an empty result fails the
  provider like a dead one, logged as having returned only `0.0.0.0` hosts, so `GetNewProxyAsync` moves on or throws
  its documented `InvalidOperationException`.

### 3.7 Settings (row 18)

Behaviour unchanged (settings A32). The warning logged when the first read fails on all three attempts says that the
store uses defaults and refuses every save until the next start.

### 3.8 Documentation (rows 8, 9, 11, 12, 17, 19, 20)

- `CHANGELOG.md` Unreleased: the three missing lines of row 9; the residual of row 11; the consequence of a backup
  restore (row 17); that a custom `RetryOptions.ShouldRetry` is consulted for non-idempotent requests only on a 429
  (row 20); and one line for each behaviour change of this epic: (1) no 1,024-level throw; (2) the `HtmlDomException`
  for raw text holding its own end tag, and the `ToString()` exception; (3) `MakeCopy` reads without limits; (4) the
  256-level XML limit, for `EpubReader.Read`, `EpubPackage.Open` and the public `ZipArchiveExt.LoadXml` and
  `LoadHtml`; (5) `EpubReader.Read` and `EpubPackage.Open` throw `EpubParseException` where other types escaped;
  (6) the `AbandonedJobTimeout` range and what Infinite gives up; (7) the two interval ranges; (8) `DeleteAsync`
  stops a local body at once; (9) a purge keeps a record until its files are gone and removes the `.corrupted-*`
  copies; (10) `StopAsync` and `StartAsync` after a cancelled start token or during a stop; (11) a resolve that
  finishes after `Dispose` throws `ObjectDisposedException` and disposes the instance; (12) the 16 MiB proxy fetch
  limit and its timeout; (13) a provider returning only `0.0.0.0` hosts fails.
- XML: `TextEncryptor.DecryptUnauthenticated`/`MigrateUnauthenticated` remarks (row 11); `RetryOptions.ShouldRetry`
  gains a summary and remarks (row 20); `JobsOptions` setters name their accepted ranges.
- `CLAUDE.md`, Background Jobs and Job cancellation: the two row-12 sentences as the code behaves (the late outcome is
  refused once the sweep has re-enqueued the job; a server restarted in the same process may run an abandoned body
  again); the restore consequence (row 17); `DeleteAsync` stopping a local body at once, while a body on another
  server or one that ignores its token can still overlap a `RequeueAsync` (row 13); the timeout and interval rules
  and what Infinite gives up (rows 4, 27).
- Game register row 13 gains "and one game-written `ZL02` file, if any exists" with this spec's reasoning (row 8).
- The source registers record their closures when the epic finishes: text register row 9's raw-text part, jobs
  register row 14 and settings register row 9, each naming this spec.

## 4. Testing

Each fix gets a regression test in the neighbouring test class of `tests/Darkraise.Core.Tests` (Darkraise.Testing,
which runs under the JIT and NativeAOT), written first and seen to fail before its fix; the acceptance tests go to
`tests/Darkraise.Core.Tests/m2-merge-review-fixes.acceptance.cs`, as for the earlier M2 epics. No test sleeps on the
wall clock: jobs tests use `ManualClock`, call `SweepAbandonedJobsAsync` directly and use `RenewalProbeStorage`
(gaining a read hook); the DI race uses a factory blocked on an event and calls the internal `GetOrCreate` directly.
A few statements are pins that hold on `master` too (A2, A11's Infinite clause, A13, A15, A31): they guard the
change, and "seen to fail before its fix" applies to the others. Row 3's failing-before test uses cap + 1 levels (a deeper document would overflow the stack of the unfixed test host);
the 100,000-level documents run only after the fix. Runs: `tools/test.sh --project core` with a filter while
iterating, the whole core suite before the final review.

## Acceptance

A1. [test, high] `XPathParser.Parse("td/a")` evaluated from one row of a 1,000-row table, each row two cells with one link each, numbers no node outside that row (`NumberedNodes` at most the nodes and attributes of that row's subtree), and returns the row's two links in document order.
A2. [test, high] Every XPath order and XPath test that passes on `master` passes unchanged, nodes of two trees included.
A3. [test, high] A book holding a 1 MiB zero-filled file (compression ratio above 200), read with `MaxCompressionRatio` raised, is copied by `EpubWriter.MakeCopy` with the file's length intact.
A4. [test, neg, high] A container, OPF, nav or NCX document whose elements nest 257 deep (the root element is level 1) makes `EpubReader.Read` throw `EpubParseException`; an NCX whose navPoints nest as deep as 256 allows reads with every level in the chapters; a nav nested 100,000 levels deep with empty anchors, and an NCX nested 100,000 levels deep, throw `EpubParseException` and do not end the process.
A5. [test, high] `EpubReader.Read` throws `EpubParseException`, with the original exception as `InnerException` where there is one, for: bytes that are not a zip archive; a corrupt deflate entry; malformed container, OPF, nav and NCX XML; two manifest items with one href where one is in the reading order or is the cover image; two toc navs; an NCX navPoint without `content/@src`; a nav anchor with an empty href; an OPF without a version; a non-numeric `playOrder`; a `playOrder` of `99999999999`; an unknown pageTarget type.
A6. [test, neg, high] An out-of-range `EpubPackageOptions` value still throws `ArgumentOutOfRangeException`, and a read of a disposed package `ObjectDisposedException`, both unwrapped.
A7. [test, high] Default `EpubPackageOptions` refuse a 64 MiB + 1 byte entry for its size and do not refuse a 64 MiB entry for its size (ratio limit raised); `MaxEntryBytes` is 64 MiB and `MaxExpandedBytes` 512 MiB by default.
A8. [test, neg, high] Setting `JobsOptions.AbandonedJobTimeout` to zero or to a negative value other than `Timeout.InfiniteTimeSpan` throws `ArgumentOutOfRangeException` and leaves the value unchanged.
A9. [test, neg, high] With `AbandonedJobTimeout` Infinite, a sweep re-enqueues no `Processing` job and the running body's claim is never renewed; the job's body runs once.
A10. [test, high] With `AbandonedJobTimeout` at `TimeSpan.MaxValue`, a sweep calls no store method, re-enqueues nothing and logs no error.
A11. [test, neg, high] Setting `MaintenanceInterval` or `AbandonedJobSweepInterval` to zero, to one tick, to a negative value other than `Timeout.InfiniteTimeSpan`, or above 4,294,967,294 ms throws `ArgumentOutOfRangeException`; Infinite is accepted, and a `MaintenanceTask` started with both intervals Infinite has called no store method when its token is cancelled and `WaitAsync` returns.
A12. [test, neg, high] For an `xmp`, a `script` and a `style` element whose content, built through the DOM, would serialise to `</` + the element's name in any case + one of tab, LF, FF, CR, space, `/`, `>`, every path of `HtmlSerialisationPaths.All` but `ToString()` throws `HtmlDomException` when that content is one text node, and the Document, Element and Inner paths throw it when the content is split across two adjacent text nodes, inside a comment child, or a nested element of the same name.
A13. [test, high] Raw text containing `</` + the name + another character (`</scriptx`), and every parsed document of the existing raw-text tests, serialise unchanged.
A14. [test, high] A document 100,000 elements deep, built through the DOM, is written by `ToHtml`, `OuterHtml`, `InnerHtml` and `Save` without an exception, with 100,000 start and end tags; a document 5,000 levels deep written with `Indent = true` and the default `IndentSize` of 4 is at most 41,120,000 characters (2 lines a level of at most 4,096 indent characters plus 16), which only the 1,024-level indentation cap meets.
A15. [test, high] Every existing `HtmlWriter` and serialisation-path test produces byte-identical output, indented output included.
A16. [test, high] `IJobClient.DeleteAsync` on a job whose body runs in this process cancels the body's token before `DeleteAsync` returns, with no clock advance; the executor then logs `Job <id> stopped after being deleted` at Information, and neither a warning nor the "cancelled by request" line.
A17. [test, high] When the read that describes a lost claim throws, the lost-claim warning is logged once and no `Job <id> failed` error is logged.
A18. [test, neg, high] With a scoped factory blocked inside its first call, `Dispose` of the scope followed by a resolve of the same service that was already past the disposed check throws `ObjectDisposedException` and runs the factory once in all.
A19. [test, neg, high] An instance whose factory returns after its scope was disposed, including one whose tracker is drained between the factory's return and the track, is disposed and not cached, and that resolve throws `ObjectDisposedException`; this holds for scoped, transient and root-container singleton instances, and A18 holds for root-container singletons too.
A20. [test, high] Purging a job deletes its history file's `<id>.json.corrupted-*` and `<id>.json.bak.corrupted-*` copies with its history file, `.bak` and `.tmp`.
A21. [test, neg, high] When one of a job's history files cannot be deleted, the purge keeps the job's record, logs one warning naming the job and the file, its complete history stays readable through the record, and the next purge with the delete succeeding removes both.
A22. [test, high] The warning for a missing `jobs.json` restored from its backup says that the last change to the file may be lost, and no longer that nothing acknowledged is lost.
A23. [test, high] After the token passed to `JobServer.StartAsync` is cancelled, `StopAsync` waits for a running body up to `ShutdownTimeout`, and a later `StartAsync` runs a newly enqueued job.
A24. [test, neg, high] `HttpProxyProviderBase.FetchStringAsync` returns null for a body of 16 MiB + 1 byte and returns a body of 16 MiB.
A25. [test, neg, high] A proxy provider that is alive and returns only `0.0.0.0` hosts makes `GetNewProxyAsync` throw `InvalidOperationException`, never `ArgumentOutOfRangeException`, and the log says that the provider returned only `0.0.0.0` hosts.
A26. [test, high] The warning logged when the first read of `settings.json` fails on every attempt says that the store uses defaults and refuses every save until the next start.
A27. [demo, high] The documentation rows are resolved by this text, read at the final review: row 9, three CHANGELOG lines (`EpubArchive` opens with `FileShare.Read`, disposes a refused stream and names its argument in `ArgumentNullException`; `HtmlNodeExtensions.Remove` takes an attribute off its element; XPath `name()` and `local-name()` return an attribute's name); row 11, the XML remarks of `TextEncryptor.DecryptUnauthenticated` and `MigrateUnauthenticated` and a CHANGELOG line saying a version-2 value under a wrong key can reach the CBC path and rarely decode to text; row 12, `CLAUDE.md`'s two sentences as §3.8 states; row 13's second half, the `CLAUDE.md` sentence on bodies that can still overlap a requeue; row 17, `CLAUDE.md` and the CHANGELOG saying a restore from the backup can run a completed job again or drop an acknowledged enqueue; row 19, the XML of `RestClient.Options` as decision 8 states; row 20, the CHANGELOG retry line and `RetryOptions.ShouldRetry`'s XML saying a custom predicate is consulted for non-idempotent requests only on a 429.
A28. [demo, high] `CHANGELOG.md` Unreleased has the thirteen behaviour lines §3.8 lists, and the 1,024-level line is corrected.
A29. [demo, high] Game register row 13 asks for one game-written `ZL02` file, if any exists, with row 8's reasoning.
A30. [test, high] `//tr/td/a` evaluated from the document over the 1,000-row table of A1 numbers each node at most once (`NumberedNodes` at most the document's node count) and returns the 2,000 links in document order.
A31. [test, neg, high] A book whose manifest declares one style sheet under two ids, neither in the reading order nor the cover image, reads as it does on `master`.
A32. [test, neg, high] `ToString()` of a document and of an element holding refused raw-text content does not throw and contains that content escaped.
A33. [test, neg, high] After the token passed to `StartAsync` is cancelled, two concurrent `StopAsync` calls both complete without an exception and the stop is logged once; a `StartAsync` made in that state before any `StopAsync`, or while a `StopAsync` is waiting on a blocked body, throws `InvalidOperationException`.
A34. [test, neg, high] A proxy response whose headers arrive and whose body never completes makes `FetchStringAsync` return null once the client's timeout has passed, and a cancellation of the caller's token still throws.
A35. [test, high] `//div/div` over a chain of 20,000 nested `div` elements returns the nodes in document order with `NumberedNodes` plus `AncestorSteps` at most 4 times the node count.
A36. [test, high] `//tr[td/a]/td` over A1's table numbers each node at most twice.
A37. [demo, high] Text register row 9 (raw-text part), jobs register row 14 and settings register row 9 record their closure by this epic.

## Riskiest assumption

That nothing else on the serialisation path recurses per level, so an explicit stack in `HtmlWriter` alone writes a
100,000-level document (A14). Verified at the spec review (Fable, 2026-12-12): the writer's only per-level recursion
is `WriteNodeTo`, `WriteElement` and `WriteChildren` (`src/Darkraise/Text/Html/Serialization/HtmlWriter.cs:385-423,
477-529, 535-568`); `ParentIsRaw` (:349), `InnerMarkup` (:321-336), the representability probe (:791-824),
`HasBlockChildren` (:928-944) and `CanOmitClosingTag` (:886-916) do not recurse; `Save` writes `OuterMarkup`
(`src/Darkraise/Text/Html/Core/HtmlDocument.cs:370-388`); `HtmlNode.AppendChild`'s cycle check walks ancestors
iteratively (`src/Darkraise/Text/Html/Core/HtmlNode.cs:462-471`), so the test builds the document bottom-up in
linear time. The next riskiest is the two-pass XPath bound (A35, A36): unverified — the plan's first task verifies it.

## Out of scope

- Rows 23 and 24: M15 epics #2 and #3 by owner ruling of 2026-12-12.
- Text register row 9's comment part (comment data containing `-->`) and names with markup characters: stay deferred.
- `ZL02` byte-order handling in code (row 8), an opt-in strict decrypt (row 11) and a save that retries the first read
  (row 18): ruled out by decision 6.
- Keeping abandoned bodies' claims across an in-process restart (row 12): ruled out by decision 7.
- A zero `PollingInterval` or `SchedulePollingInterval` polls the store without a wait, and a negative one ends the
  loop: outside the three adjacent items of decision 2; merge-review register row 28, deferred (Fable ruling).

## Critic findings

Architecture critic (`dforge:judge-opus`, 2026-12-12): 1 Blocker, 2 High, 8 Medium, 6 Nit. Every Blocker, High and
Medium finding was fixed in the spec, and every Nit was taken.

- **Blocker, fixed.** A `_disposed` re-check under the per-service lock cannot close row 26, because `Dispose` never
  takes that lock. The tracker is now the synchronisation point (`TryTrack` fails once drained; decision 8, §3.5,
  A19 with a drain between factory and track).
- **High, fixed.** Numbers local to each sort would number a whole document once per step. The per-evaluation cache
  stays and only an unnumbered enclosing subtree is numbered (§3.1, A30).
- **High, fixed.** A per-text-node check is bypassed by adjacent text nodes, a comment child or a same-name element.
  The check now runs over the element's serialised content (§3.2, A12).
- **Medium, fixed.** Capping three recursive walkers misses the BCL's recursive `XElement.Value`; the depth is now
  capped once at XML load (decision 8, A4 with an empty-anchor nav).
- **Medium, fixed.** `LoadIntoBufferAsync` caps nothing after a default `GetAsync`; the fetch sends with
  `ResponseHeadersRead` (§3.6).
- **Medium, fixed.** Two concurrent `StopAsync` calls could both run and throw; they share the first stop's task
  (A33).
- **Medium, fixed.** A record kept by a purge logged nothing, and the `.corrupted-*` search scanned the directory per
  job; one warning per kept record, one enumeration per purge (A21).
- **Medium, fixed.** A delete of a running local job would end in a fault-like warning; it logs at Information
  (A16).
- **Medium, fixed.** `ToString()` must not throw; it writes refused content escaped (A32).
- **Medium, fixed.** Refusing every duplicate href would break books that read today; only ambiguous lookups are
  refused (A5, A31).
- **Medium, fixed.** What Infinite gives up (every server sharing a store, remote stop, lost-claim detection) is now
  documented (§3.4).
- **Medium, fixed.** Transients built after `Dispose` leaked too; they go through `TryTrack` (A19).
- **Nit, taken.** On an underflowing cutoff the sweep calls no store method, so MySQL never sees year 1 (A10).
- **Nit, taken.** A `StartAsync` in the cancelled state throws instead of doing nothing (A33).
- **Nit, taken.** Options are validated before the wrapped region; `ObjectDisposedException` and `ReadItem`'s
  one-at-a-time error pass unwrapped (A6).
- **Nit, taken.** Roots of separate trees are ordered by first meeting through the kept cache (§3.1).
- **Nit, taken.** A provider with only `0.0.0.0` hosts is logged as such (A25).

## Review rulings

Fable spec review, round 1 (`dforge:judge-fable`, 2026-12-12): 22 rulings, 0 undecided, 0 Blocker and 0 High open;
every ruling is applied above.

- Decisions 2, 3, 5, 6 and 7 — confirmed; row 8's reasoning holds in the code.
- Decision 4 — the `ToString()` exemption is stated in the decision it narrows; `ToString()`'s xmldoc updated.
- Raw text — carriage return joins the terminators (High: the injection survived without it).
- Raw text — a node written on its own under a raw-text parent is checked over what that call writes; A12 split by
  path kind.
- Proxy fetch — bounded as a whole by `client.Timeout` through a linked source; A34 (High: `ResponseHeadersRead`
  took the body out of the timeout).
- XPath — at most two numbering passes per tree, bounded ancestor walks, `AncestorSteps`; A35, A36 (High: no cost
  bound on deep documents).
- Intervals — 1 ms floor; `JobExecutor` floors its renewal interval at 1 ms.
- A11 — the Infinite clause is a pin observed through store calls.
- Row 7 — `OverflowException` wrapped; only `InvalidDataException` wrapped around `new ZipArchive`.
- Row 19 — the options sentence corrected (`JsonSerializerOptions` and `TypeInfoResolver` per request for bodies).
- Row 6 — indentation width capped at level 1,024; A14 bounds indented output.
- Row 16 — delete order and the set of copies stated; a kept record keeps its complete history.
- Row 21 — `StartAsync` throws while the stop is unfinished; the stop clears its task before resetting `_starting`.
- Rows 15 and 26 — `RegisterInstance` uses `TryTrack` without disposing a refused instance.
- A28 — the thirteen CHANGELOG lines listed in §3.8; decision 1 names every changed public surface.
- Polling intervals — out of scope, merge-review register row 28 deferred.
- A27 — no longer a question: decisions 6 and 7 and the rows' own text make documentation their resolution; one line
  per row.
- Check 4 — `TryTrack` keeps disposal order, the raw-text buffer changes no parsed output, 256 levels refuses no real
  EPUB, the XPath design returns no wrong order, the shared stop task is sound.
- Decision 8's other bullets — confirmed as written.
- Riskiest assumption — verified; the evidence replaces "unverified".
- Register coverage — every row has a statement; row 13's second half documented; source-register closures (A37).
- Nits — A1, A4, A16, A22, A26 and the row 8 paragraph reworded.
- Plan review, 2026-12-12 — A14's indented bound corrected: 100,000 levels indented under the 1,024-level cap is about 815 million characters, so the bound is measured on 5,000 levels (auto-run ruling).
