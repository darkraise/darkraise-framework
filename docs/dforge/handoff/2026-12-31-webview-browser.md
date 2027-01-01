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
- 2026-12-31: phase 3 done: requests of scripts, early pages, modules, frames, storage by site, and among what the reviews
  asked for `Proxy`, `BigInt`, the DOM members that libraries call and Annex B. The findings 46 to 95 are fixed with tests.

Limits here: heavy jobs one at a time, 3 GB and 6 processors together. The disk had 9.5 GB free on 2026-12-31: remove
finished checkouts. A strict build of the whole core needs more than 3 GB: run it alone with up to 6 GB.

A build of the whole core fits into 3 GB with `DOTNET_GCConserveMemory=7 DOTNET_gcConcurrent=0
DOTNET_GCHeapHardLimitPercent=0x55` and `-p:RunAnalyzers=false`; with the analyzers it does not. The quick check runs them
over Web, Layout and Scripting, CI over the rest. Fonts of the book tests and `djvu.zip` are LFS files, fetched here.

## Resume here (2027-01-01)

The owner asked to stop after round 2 of phase 4 and to go on in a new session. While round 2 is not merged:

- It runs as a workflow of the old session, in three checkouts below
  `/var/tmp/claude/claude-0/s/071789503591/scratchpad/wt/` (`page`, `words`, `speed`), on the branches
  `feat/webview-browser-page`, `-words` and `-speed`. They end with that session; their commits stay.
- To finish it: a whole green run on each branch, a review of each diff, the open points of
  `artifacts/handoff/round2-findings.md` (not in git) fixed with tests, then the merge into `feat/webview-browser`, a whole run and
  a replay of all 30 pages. Remove the checkouts and branches then: the disk has about 5 GB free.
- The scripts that run tests and replay pages are in the scratchpad named above, with copies in `artifacts/handoff/tools`; the
  recordings of the pages are in its `sites/data` only and never enter the repository.

Then round 3 of phase 4, the end of phase 4 and phase 5, as the plan says. Nothing is pushed.

## Open

5. Accepted: pages from local files share the cache partition `null`. No page of a web server is ever in it.
- A body that keeps sending a few bytes within each idle limit has no limit on its whole time.
- `WebPage.GoAsync` to an entry that is not kept any more loses the page shown (`WebHistoryEntry.CanLoad` tells).
- `PaintDeepNestingTests` overflowed its 512 KiB stack once under load, which ends the whole test program.
- Never run so far: Windows (175 `WebView` tests need it), NativeAOT, the message boxes, a strict build of all of core and
  of the control.

Decided by the owner on 2026-12-31:

- An address of the internet that redirects into the local network stops at "Open anyway" (done; the way back to a local server
  that the user opened is free).
- Pages of the web may run code made from text (`eval`, `new Function`, timers with a string), within the limits of all scripts,
  unless the site's `Content-Security-Policy` forbids it. Local pages may not (D9). Done, with the `with` statement.

## Phase 4

- `tools/webview/sites.mjs` records a page once and replays it in Chrome and in our engine. 29 pages are recorded, outside the
  repository; the thirtieth refused the visit and needs a substitute. First look: 9 good, 10 usable, 8 poor, 2 broken.
- Round 1 is merged (styles, old HTML, columns; custom elements, shadow trees, sheet objects; scripts, Intl; speed). Nearly all of
  Chrome's text on 26 of 30 pages; GitHub 56 %, VnExpress 41 %, The Verge 81 %, Al Jazeera 83 %. 10,401 web tests pass.
- The WordPress news page is the thirtieth.

## Known gaps of phase 3

- A page cannot reach into the documents of its own frames (by design), and of the script rules of `Content-Security-Policy`
  only the one about code made from text is enforced.
- Missing: `customElements`, `attachShadow`, `WebSocket`, `EventSource`, `Worker`, `indexedDB`, `canvas`, `crypto.subtle`,
  `contentEditable`, web fonts, the `src` property of `input type=image`.
- `console.log` calls an object's own `toString`. Without a list in `allow`, a frame that moved to another origin loses the
  clipboard.
- Read in the code, not shown: a form field of a `DOMParser` document may keep an old value after its attribute changed, and
  `WebView.Completed` may be raised twice.
- jQuery 3.7, axios and React 18 worked; Vue, Alpine, htmx and others were not run again since the DOM members came.
