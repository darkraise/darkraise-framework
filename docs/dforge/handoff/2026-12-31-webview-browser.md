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

Rounds 1 and 2 of phase 4 are done and merged into `feat/webview-browser`; no other checkout or branch of this work is left,
nothing runs and nothing is pushed. The owner asked to stop here and to go on in a new session.

Next, in this order:

1. Round 3 of phase 4: the gaps under "Phase 4" below, those that hurt most pages first, and the two
   decisions below that are to do. The plan is three lanes at most, each in
   a checkout of its own, with one review each.
2. Web fonts, as decided below.
3. The end of phase 4: every web test, the window tests, the `WebView` classes of Win32UI, the architecture checks, the core
   suite, a build of the browser; pictures of the pages by eye.
4. Phase 5 as the plan says: the security review of the network code, a fuzz target for each new parser, the entry in the demo
   app, READMEs, one CI run at the end with captures in dark and light, and the checklist for the owner's hand test on Windows.

Checked at the merge (`a15334dc92`): 10,866 web tests, 73 window tests on Linux, and the architecture checks (17 failures, all
files of Git LFS that are not fetched here). Never run: Windows, a NativeAOT build of the browser itself, the fuzz targets, tests
in `Category=Timing`; the core suite not since phase 3.

Tools, outside git: scripts in `/var/tmp/claude/claude-0/s/071789503591/scratchpad` (`S` below), with copies and the reports of
both rounds in `artifacts/handoff`. They hold absolute paths to `S`, so keep that folder or change them.

- `S/run1 CHECKOUT TEXT...` builds and runs the web tests with a text in their name; `S/webshards CHECKOUT` then runs all of them
  in 24 parts, five at once (under 3 minutes; it says INCOMPLETE when it was cut off). Read the result lines, not the exit code.
- `S/round.sh` runs all web tests and compiles the page command ahead of time; `S/replay.sh` replays all 30 pages in Chrome and
  in ours and writes the table. The recordings are in `S/sites/data` alone and never enter the repository.
- `S/w32v.sh "Browser.Browser*" "Browser.PageIssue*" "Browser.SignIn*"` and `S/guards.sh` are the window tests and the
  architecture checks. All go through `S/heavy`, one job at a time; "nothing was run" means send it again.

Decided by the owner on 2027-01-01:

- A task of a page's scripts may take 3 s until somebody clicks or presses a key in the page, then 1 s as before. This replaces
  that part of D10. Done in round 2.
- `navigator.userAgent` says what the browser's requests say. To do in round 3: scripts read `PageNetworkOptions.UserAgent`, where
  today they get a text of their own (`DomBindings.Services.cs`; `appVersion` in `DomBindings.Reflected.cs` goes with it).
- Web fonts come into the plan, after round 3 and before the end of phase 4. They are what a reader notices most now: headlines,
  and icon fonts that show words or boxes. A font file is untrusted input: limits, the rules between sites, and a fuzz target.
- A page may reach into the `about:blank` frames that it made itself, and into no others. To do in round 3; VnExpress has an
  empty box at its top without it.

- 2027-01-01: `master` with .NET 11 is merged in (`b65bec0cc1`). Round 3 is done, reviewed and merged (`9199f0ff25`), 11,398 web
  tests pass: the two decisions on `userAgent` and blank frames; highlights, `ImageData`, trusted types, databases; `::first-letter`,
  `border-image`, `image-set()`, `text-wrap`, list pictures; 10 to 30 % less processor time on most slow pages. What it left is under
  "Left by round 3". Next: web fonts, in the checkout `S/wt/fonts`, branch `feat/webview-browser-fonts`.
- Web fonts, the design for the step after round 3: the core reads the font with its own reader (`Text/Fonts`, WOFF and WOFF2
  too), shapes with `Text/Shaping` and measures it in a measurer around the host's; a font of a page is painted as glyph
  outlines on every renderer, Direct2D too, so no system library ever reads a font file of a page. Sixteen of the recordings hold
  font files. In Chrome's comparison the box font stays, and a second table with the page's fonts is made.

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

- `tools/webview/sites.mjs` records a page once and replays it in Chrome and in our engine. 30 pages are recorded, outside
  the repository. First look, before round 1: 9 good, 10 usable, 8 poor, 2 broken.
- Round 1: styles, old HTML, columns; custom elements, shadow trees, sheet objects; scripts, `Intl`; speed.
- Round 2: `innerText`, scripted animations, IndexedDB for the life of a page; subgrid, `clip-path`, line breaks and table cells
  as Chrome has them; less memory and time for scripts and styles; a failed allocation ends a page and not the browser.
- The thirtieth page is the WordPress news. All 30 pages now end normally with 97 to 100 % of Chrome's text, and 13 of
  them, GitHub and Al Jazeera too, have every box where Chrome has it. Boxes differ much only on The Verge (2,085 of 4,211) and VnExpress (2,519 of
  3,171, moved by one empty advertisement box). Use in the window was not tried, so the goal is not counted as met.

Left by round 3:

- The Verge: an advertisement box 380 px wide where Chrome has 300 moves half of its elements; scripts take most of its time.
  VnExpress: 450 elements, its menu depends on which of two scripts comes first. css-tricks: 73 layouts while it loads.
- Scripts run after the whole document is read, not while (w3c-spec, 279 elements). Vertical writing (mdn-array, 121).
- Layouts and frames during loading became cheaper, not fewer. Collecting memory was not measured again.
- Random pages: 48 of 1,000 differ (seed 7). A layout that reuses boxes differs from a fresh one in about 17 of 10,000 random
  changes, mostly by a right margin; the cause is not found.
- No 2D canvas, `crypto.subtle`, `OfflineAudioContext`, `initial-letter`, ruby; IndexedDB keeps nothing between visits.
- `eval` does not ask a `default` policy of trusted types, and `trusted-types-eval` is unknown: both refuse more than Chrome.

## Known gaps of phase 3

- A page cannot reach into the documents of its own frames (by design), and of the script rules of `Content-Security-Policy`
  only the one about code made from text is enforced.
- Missing: `WebSocket`, `EventSource`, `Worker`, `canvas`, `crypto.subtle`,
  `contentEditable`, web fonts, the `src` property of `input type=image`.
- `console.log` calls an object's own `toString`. Without a list in `allow`, a frame that moved to another origin loses the
  clipboard.
- Read in the code, not shown: a form field of a `DOMParser` document may keep an old value after its attribute changed, and
  `WebView.Completed` may be raised twice.
- jQuery 3.7, axios and React 18 worked; Vue, Alpine, htmx and others were not run again since the DOM members came.
