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

## Open

5. Accepted: pages from local files share the cache partition `null`. No page of a web server is ever in it.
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

## Known gaps of phase 3

- A page cannot reach into the documents of its own frames (by design), and the script rules of `Content-Security-Policy` are not
  enforced.
- Missing: `customElements`, `attachShadow`, `WebSocket`, `EventSource`, `Worker`, `indexedDB`, `canvas`, `crypto.subtle`,
  `contentEditable`, web fonts, the `src` property of `input type=image`.
- `console.log` calls an object's own `toString`. Without a list in `allow`, a frame that moved to another origin loses the
  clipboard.
- Read in the code, not shown: a form field of a `DOMParser` document may keep an old value after its attribute changed, and
  `WebView.Completed` may be raised twice.
- jQuery 3.7, axios and React 18 worked; Vue, Alpine, htmx and others were not run again since the DOM members came.
