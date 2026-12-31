# Darkraise Browser: where the work stands

Plan: `docs/dforge/plans/2026-12-31-webview-browser.md`. Contracts and window states:
`docs/dforge/specs/2026-12-31-webview-browser-contracts.md`. Branch `feat/webview-browser`.

- 2026-12-31: phase 0 done: contract types with tests, the spec, and `tools/web-check.sh`, the quick check of the web folders
  (17 s with a filter, 66 s whole).
- 2026-12-31: phase 1 done: network, page loading, history, forms, downloads and the members of `WebView`, joined
  (`WebPageOverNetworkTests` loads whole pages from local servers) and reviewed. The findings 1 to 29 of the automated reviews
  are fixed with tests, but for 3 and 5 below. 7,536 web tests pass; the HTML, book and document tests too.
- 2026-12-31: phase 2 done: the window, `samples/Darkraise.Browser`, by the design in the spec, reviewed twice; the findings
  30 to 45 are fixed with tests. 7,869 web tests and 69 tests of the window pass, and the architecture checks of
  `Darkraise.Tests` (`*Layering*`, `*Portability*`, `*Aot.*`, `*Guard*`), which every phase runs at its end.
- 2026-12-31: phase 3 is built and merged here (b2f10af411): requests of scripts, early pages, modules, frames, storage, and what two
  reviews found, among it `Proxy`, `BigInt`, the DOM members that libraries call and Annex B. 8,845 web tests and 73 tests of the
  window passed. The findings 46 to 86 below are being fixed by a second workflow in the checkouts of
  `feat/webview-browser-load`, `-fetch` and `-modules` (`git worktree list`); all ends in `-load`.

Limits here: heavy jobs one at a time, 3 GB and 6 processors together. The disk had 9.5 GB free on 2026-12-31: remove
finished checkouts. A strict build of the whole core needs more than 3 GB: run it alone with up to 6 GB.

A build of the whole core fits into 3 GB with `DOTNET_GCConserveMemory=7 DOTNET_gcConcurrent=0
DOTNET_GCHeapHardLimitPercent=0x55` and `-p:RunAnalyzers=false`; with the analyzers it does not. The quick check runs them
over Web, Layout and Scripting, CI over the rest. Fonts of the book tests and `djvu.zip` are LFS files, fetched here.

## Open

3. Before `iframe` (phase 3): `GetScriptCookies` and `SetScriptCookie` take every page as its own top page. Both take the
   `NetworkInitiator` then, and a frame of another site gets and sets `SameSite=None` cookies alone. The cache's partition
   then also tells whether the page that asks is of the top page's site.
5. Accepted: pages from local files share the cache partition `null`. No page of a web server is ever in it.
- Before `fetch` (phase 3): `NetworkRequest` has no redirect mode, no-cors against cors, referrer policy or CORS check of the
  answers of redirects, and `Access-Control-Request-*` headers of a page are dropped.
- A body that keeps sending a few bytes within each idle limit has no limit on its whole time.
- `WebPage.GoAsync` to an entry that is not kept any more loses the page shown (`WebHistoryEntry.CanLoad` tells).
- "Reopen closed tab" and the tabs of the last time keep an address and not who led there, so they load as the user's own. What
  is left of that is a redirect into the local network, which the owner's answer below decides.
- `PaintDeepNestingTests` overflowed its 512 KiB stack once under load, which ends the whole test program.
- Never run so far: Windows (175 `WebView` tests need it), NativeAOT, the message boxes, a strict build of all of core and
  of the control.

For the owner: may an address of the internet that the user opened lead the browser on, by a redirect, into the local
network? Now it may, as in browsers without private network access. The other way is to stop with "Open anyway".

For the owner: may pages of the web run code made from text (`eval`, `new Function`, `setTimeout` with a string)? Decision D9 refuses
it since local pages alone were shown. Underscore templates, Knockout and Alpine need it.

## Open findings of phase 3 (automated reviews of the lanes' commits; check them once the lanes are joined)

46. **High.** `PageStep.Redirected`, `PageRequestHeaders.ReferrerFor`: each redirect works out the referrer anew from the whole
    address, so a server that answers with `Referrer-Policy: unsafe-url` hands the next one the path and query. What was sent
    in one step is what the next begins with; a redirect only takes away.
47. `CrossOriginRules`: whether a `Content-Type` needs a preflight is decided with the parser of answers, which splits at commas:
    `application/json, text/plain` passes as `text/plain`. The value is one type, and one with a comma is never safe.
48. `HttpPageNetwork.CrossOrigin.cs`: an opaque answer tells its last address and that it was redirected. A script is told
    neither; what the host needs stays internal.
49. `WebPage.DocumentScripts.cs`: scripts are read into code ahead of their turn without a limit of what waits: many large
    scripts behind a slow one hold memory that nobody counts. The code that waits has a budget and counts as the inserted
    texts do; past it a script is read when its turn comes. It is let go once it has run, and the queue when the engine stops.
50. `WebPage.Arrival.cs`: `_placesOfImports` and `_importers` grow with the addresses that a script makes up, and each new one
    searches all style elements. Both are bounded by number and by length of text, asked only for a sheet that is really read,
    and emptied once the load has ended. The lane has added a bound by number since, but
    past it `PlaceOfImport` gives `default`, the first place in the document, before which no script may run, and not `None`.
51. **High.** `DomStream.cs`, `StreamTee`: closing, failing, canceling, reading and pulling go from a stream to the branches of its
    `tee()` by plain calls, so a script that tees a branch over and over (100,000 deep) overflows the native stack, which ends
    the whole browser and no `catch` stops. Each step to the next stream is a microtask or comes from a list of work, and a
    test closes, fails, cancels and reads such a chain. The same is asked of every other chain a script can build: responses
    cloned from clones, streams made from streams, signals that follow signals.
52. `DomBindings.Streams.cs`, `StreamIterator.InTurn`: the value that waits in a queued `return(value)` is held by a closure that
    the heap does not see, so a script holds memory past its limit. Whatever a waiting step holds is visited by `Trace`; look
    at every other use of `After` for the same.
53. `WebPage.Scripts.cs`, `LaidOut`: until the last script of the document has run, a layout that a script made necessary counts to
    nobody's time. A page whose last script never comes thus keeps timers and events that lay it out without end, past the
    half of the time that scripts may take. Only a layout after a script of the document itself is free, and all of
    them together have a limit for each load.
54. `WebPage.Storage.cs`: the 1,000 `storage` events that may wait are counted only until each is posted, not until the page has
    heard it, and not by size (a value has up to 5 MiB). One tab that writes without end fills the memory of another of the
    same site that is slow or held. An event counts, with its text, until it is dispatched or dropped, also when the page goes.
55. **High.** `ScriptRequests.Send`: requests that outlive their page (`sendBeacon`, `keepalive`) are limited by the bytes of
    their bodies alone and pass the queue, so without a body a page starts any number at once and they go on when it is gone.
    Their number has a small limit too, and each a short time to end once the page has gone or its scripts were stopped.
56. `DomBindings.Requests.cs`: `clone()` of a `Request` or `Response` copies its list of headers without counting it to the heap;
    a list of headers has no limit of its own either. The copy is counted before it is made, and a list has a largest number.
57. `DomHeaders.Add` searches the whole list and counts no step, so building a long list runs past the script's time. It
    counts as `Get` and `Set` do.
58. `DomXhr.Send`: turning the body into text runs the script's `toString`, which may call `open` or `send` of the same object, after
    the state was checked. Two requests then share one object, and an old one tells its events to the new one, by which a
    script hears of an upload that a preflight should have hidden. The state is checked again after the body, and what a
    request tells goes to its own run alone.
59. `DomXhr.Send`, `DomBindings.QueueTask`: the bytes of a `data:` or `blob:` address wait in a closure that the heap does not see (as
    52), any number of them at once. What waits is traced, and its number has the limit of the other requests.
60. **High.** `DomBindings.InertDocuments.cs`, `DomMarkup.cs`: `DOMParser` reads `noscript` as elements, but `innerHTML` writes its text
    raw, as in a page with scripts. Text such as `&lt;/noscript&gt;&lt;img onerror=…&gt;` in it thus turns into real elements,
    which gets hostile markup past the cleaners that sites use (parse, clean, write). In a document without scripts the text of
    `noscript` is escaped (HTML, serializing fragments); a test parses, writes and parses again.
61. A node held from a parsed document keeps all of that document in memory, which `TraceTree` does not count when the node was
    taken out of it. The document of a node that is not the page's is traced with it, and the content of templates.
62. Not shown yet: `click()` on a link, button or label in a parsed document may act on the page, `javascript:` included. Nothing
    in such a document leads anywhere, submits or runs.
63. Not shown yet: `createElement("a:")` in a parsed XML document gives an element with an empty name, which may throw past the
    script. By the DOM standard `createElement` takes the whole text as the name.
64. `WebPage.DocumentScripts.cs`, `RunAndTakeWritten`: every script that `document.write` adds stays in `Load.Scripts`, with its element and
    text, after it has run and was taken out. A script that writes the next one without end holds memory that nobody counts.
    What has run is let go; only the queues hold what waits, and they are traced.
65. `DomBindings.Writing.cs`, `EndWriting`: whether each written script is in the document is looked up by walking to the root,
    outside any task and so outside the time of scripts: many scripts, written deep in the tree, hold the window. The
    check belongs into the task, or takes the same time for any depth.
66. `ImportMaps.cs`: the `integrity` part of an import map is read and left out in silence (the lane was told so). A module that does
    not match its hash runs then. The hash of an address goes to `SubresourceIntegrity.Matches`, which modules with the attribute
    use already; the element's attribute comes first.
67. `ImportMaps.cs`: for each scope of a map all names known so far are looked through without `Heap.Step`, and the limit of
    comparisons is looked at only for a scope with rules, so many empty scopes hold the window past the time of scripts.
    The search counts its steps, and `comparisons` cannot run over.
68. `Heap.cs`, `Measure`: a script engine stopped for its memory gives its part of the frames' common limit back at once, while
    its page still holds all of it. Frames that fill up one after the other, or are put in again and again, hold many times the
    limit. The part is given back when the memory can go: when the page closes, or once the stopped engine has let go of
    everything. A test fills several frames and looks at what is held together.
69. **High.** `WebPage.History.cs`, `GiveOwnEntry`: the entry it makes has no `Allows`, so it allows everything, and `Begin` takes the
    entry's word over that of the navigation. A sandboxed frame that is loaded again leaves its sandbox and gets the origin of
    its address, with that site's cookies and storage. The new entry has the limits of the old one, and what is stored only
    narrows what the frame allows now. A test loads a sandboxed frame three times, by each way, and looks at its origin.
70. **High.** `WebPage.FrameRights.cs`, `Lead`: a window that a sandboxed frame opens has the sandbox for its first page alone; when that
    page goes on by itself, the next one is free. The sandbox belongs to the window until the user goes elsewhere in it.
71. `WebPage.FrameRights.cs`, `MayWriteClipboard`: `allow` is searched for the text `clipboard-write`, so `clipboard-write 'none'` and
    `x-clipboard-write` allow it, and so does a list with other origins. It is read as the policy it is: features between semicolons,
    each with its list of origins, compared with the origin that the frame shows now; without a list that of its `src`.
72. `WebDocumentReader.cs`, `Parse`: a text file shown as a page counts as the few words of the page around it, not as its own
    text, so frames of large text files pass the limit that all frames have together (`FrameDocuments.Take`), and the text is not cut at
    `MaxInputLength`. The text is cut there and counts in `ParsedLength` and `ParsedNodes`.
73. `AnswerCache.cs`, `PartitionOf`: `WebSite.Of` is "null" for every opaque origin, so all sandboxed frames in one site's window share
    a part of the cache, and one finds out by the time an answer takes what another has loaded. An opaque origin has a part of
    its own, or no cache.
74. `PortEnd.cs`: a message that is dropped (its port is closed, its page has ended, there is no room, nobody listens) stays the
    `Carrier` of the ports sent along, so the other end of such a port, which a script may hold, keeps the data, and nothing
    counts it. Every way that drops a message gives up its ports; a test sends large data with a port to a closed port, again and again.
75. `DomXhr.cs`, `DocumentOf` (since 34d592a11f): the XML document of a request skips `DomBindings.Inert`, so nobody hears of its changes:
    live lists, `MutationObserver` and ranges in it stay as they were, and the text of its `style` attributes is not counted.
    It takes the way of `ParseDocument`, which tells whether the markup was whole. A test changes a `responseXML` document and
    looks at a live list and an observer.
76. `DomBindings.Rejections.cs` (since 9a9f16db45): a promise that a script of another origin rejected is kept from `unhandledrejection`,
    but marked as told, so a later `catch` fires `rejectionhandled` with its reason. A muted rejection fires neither.
77. The same file: whether a rejection is muted is read from where its error object was made. A reason that is no error object
    (`Promise.reject("text")`) has no such place and counts as the page's own, so the page reads it. The promise keeps the
    script that ran when it was rejected (`Realm.RejectPromise`), and that one decides.
78. The same file, `QueueRejection`: the promises that wait for their event are held by closures in `_requestTasks`, which the heap
    tracer does not see (as 59), and their number has no limit. They wait where they are traced, up to a limit; past it
    they go to the report at once.
79. `WebPage.Leaving.cs`, `MayLeave`: the answer is kept only after the box closes, and without an act not at all. Whether a page
    can ask again while the box is open (it runs the window's messages) is not shown yet. Nobody is asked while a box is open: a
    second way out is refused. A test asks again from within `ManualWebHost.ConfirmLeave`.
80. **High.** `ScriptEngine.cs`, `ErrorOf`, with `JsProxy.Class` (since 0f47469fc4): `Class` throws for a revoked proxy, and
    `RunMicrotasks` calls `ErrorOf` outside any task, so `Promise.reject` of a revoked proxy may end the whole browser.
    Describing an error never throws and runs no script: a proxy gets a fixed text, and `DataString` does not look into one. Tests throw
    a revoked proxy, and one with traps, and reject promises with both.
81. `Realm.Json.cs`: the names that `JSON.stringify` takes from a replacer list are kept without being counted. A proxy with a huge
    `length` gives new ones without end, until the time of the task is over. Each kept name is counted, as in `for…in`.
82. **High** for what the plan promises (nothing freezes the window). `DomBindings.XPath.cs`, `Evaluate`: .NET's own string functions run
    on texts of any length without a step. `translate()` looks up each character of one text in the whole other, so two long texts
    hold the window far past the time of scripts. `translate` and the searches (`contains`, `substring-before`, `substring-after`) get a limit for
    the length of their texts, or are our own and count steps. A test evaluates two long texts with a short time.
83. `DomXPath.cs`: a compiled expression, many times larger than its text, and the resolver it holds are not counted (`Trace`), so a
    script that keeps many passes its limit. A size from the text's length is allocated and traced, and the resolver visited.
84. `DomBindings.Attributes.cs`, `Named`: goes through all attributes of the element without a step; `HtmlElement` has a lookup by name. The
    same way through all of them is in `DomNavigator.Attribute` (`DomXPath.cs`), once for each property that XPath reads.
85. `WrittenMarkup.cs`, `Add` (since 357d6e317e): a text for `document.write` is gone through character by character without reading the
    clock, and each start tag looks through up to 256 open names three times. One very long text of short tags holds the window past the time
    of scripts. The loop calls `Heap.Pace`, a tag counts its steps, open `svg` and `math` elements are counted, and nothing is
    looked at once it is too deep. The check of 65 is still outside the task in `EndWriting` of this commit.
86. `ScopeResolver.cs`, `MapArguments` (since 8b31d211ed): for a function in sloppy code that uses `arguments`, each function declared in
    it is compared with each parameter, without a step, and nothing limits either number. A script with tens of thousands of both
    holds the window past the time of scripts. `Scope.Find` gives the binding of a name at once, and each look counts a step.
87. `Realm.Promise.cs`, `RejectPromise`, with `DomBindings.Rejections.cs` (since f61ea4bf39, the fix of 77): who rejected a promise is the
    script that runs, and none runs when a rejection goes on by itself: a rejected promise given back by an async function or a
    `then` handler, `Promise.all`, `race` and `any`, `finally`. Such a rejection of a script of another origin counts as the page's
    own, and since the error's own place is not looked at any more, even one with an error object tells its reason. What is
    adopted or combined hands on who rejected it (`PromiseThenableJob`, `PromiseFunction`, `PromiseCapability`), and a
    rejection is muted when either the one who rejected or the error's place is. A test for each of these ways, with a text and with an error.
88. `WebDocumentReader.cs`, `Parse`: the page around a text or an image is parsed with what is left for all frames. With 100 to about 240
    characters left it is cut before its `pre` or `img`, and `QuerySelector(…)!` is null: an exception in the load, which a page can
    bring about by filling its frames. Our own markup is parsed with options of its own; the limit is for the file's text alone.
89. `WebPage.FrameView.cs` (since dde3b73205): once the layout of the page was stopped, a frame whose script memory is full is not
    released any more, while `WakeOfFrames` asks to be woken at once for it, so the window's thread never rests. Whatever
    `WakeOfFrames` wakes for is done in that state too, or does not wake; the same is looked at for `IsDue` and `OwesLoad`.
90. **High.** `DomBindings.Frames.cs`, `QueueMessage` (since the lane's 3909057d52 or a commit after it): the message is put into the queue,
    then `QueueTask` counts memory, on the heap of the page that sends. A page at the end of its memory for a task stops there, and its message stays
    without a task. The next message, from anyone, runs the task that takes it, and gives it that sender's `origin` and `source`: a frame
    speaks in the name of another site. The origin and the source belong to the message itself, and the memory is counted before
    anything is queued. A test stops a sender there and lets another origin send. Look at every other queue that is kept beside `_requestTasks`
    (ports, rejections of 78) for the same.
91. `DomBindings.Frames.cs`, `Drop`: a message refused for its target origin, or that nobody hears, closes its ports, and the sender hears `close` at the other
    end: so a page finds out which site a frame shows, for example whether a user is signed in. What waits there is let go without an event
    in both cases.
92. `DomMarkup.cs`, `IsRaw` (since 3ca1305f37, the fix of 60): a `noscript` made by `createElement` or read as XHTML in a document of scripts does not
    bear `IsReadWithoutScripts`. Put into the page, its text is written raw, and text that looks like a tag becomes one. Every
    `noscript` that is made for, or taken out of, such a document bears the mark.
93. `DomBindings.Element.cs`, `RunsScriptsIn`: for a `template`, `outerHTML` and `insertAdjacentHTML` with `beforebegin` or `afterend` put the markup
    beside it, into the page, but read it as in the template's content, without scripts: what stands in a `noscript` becomes elements,
    whose handlers run. The node that the markup goes into decides. A test for each place, in a page and in an inert document.
94. `WebPage.Storage.cs`, `HearStorage` (since 9fbbff37ed, the fix of 54): the address that each waiting `storage` event holds, made anew for each, is
    not counted. No limit for the address of `pushState` and a fragment was found, so a page with a very long one fills the memory of
    another of its site by 1,000 small changes. The address counts with the event, is made after the check, and an address
    that a script sets has the limit of `FormSubmission.MaxAddressLength`.
95. `ScriptEngine.cs`, `MaxDescribedText` (raised to 100,000 by 632ae974d5) with `DomBindings.Rejections.cs`: one long text rejected 1,000 times gives as many
    copies of its first 100,000 characters, name and message each, about 200 to 400 MB for a page and again for each frame, and
    `TraceRejections` does not count them. The texts of waiting rejections are counted, or made only when the event was not taken;
    what is described outside of a task has a common limit for each checkpoint.
