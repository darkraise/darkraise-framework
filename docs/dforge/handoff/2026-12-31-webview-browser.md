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

## Resume here (2027-01-02)

The programme is finished: on 2027-01-02 the owner decided to merge it into `master` and end it there. What is left is the
hand test on Windows (`2026-12-31-webview-browser-hand-test.md`).

- Round 3 of phase 4 and web fonts are done. A page's fonts (`@font-face`, `document.fonts`) are read, shaped and drawn by the core
  alone; "Fonts of the page" in `src/Darkraise/Web/README.md` tells how, with the limits. With its own fonts every recorded page
  ends normally; twelve of them were compared with Chrome by eye.
- Phase 5: the network code was reviewed and its findings fixed with tests; the fuzz targets `web-headers` and `web-page` are new
  and `js-parse`, `css-parse` and `page-font` read more; the demo app has the page "Darkraise Browser" and the section "Fonts of
  the page" under "WebView". The fuzz runs here took 2 to 4 minutes each, and no campaign of an hour has run.
- A click or a hover that a host sends further than a window away from what is shown works again (`c748b33373`).

The CI run at the end (2027-01-02), its captures looked at in dark and light: Direct2D draws a font of a page as it draws the same
font of Windows, at 100 % and 150 %, and all 31 states of the browser window look right but for two faults, fixed since: the
suggestions had a scroll bar they did not need, and a capture showed black corners around the menu. The comparison of the
page captures with Chrome's is green. The Windows suites found one fault of the engine: a tree at the depth limit overflowed a
512 KiB stack there. Each level holds less now (396 KiB at most on Linux, 505 before), and the tests leave other systems 432 KiB.

On `2bd9583321` the push run (53229293240) and all Windows suites (53229295271) are green.

Decided by the owner on 2027-01-02, before the merge, and built:

- One memory limit for each page with its frames, `WebLimits.MemoryBudget`, 1 GiB ("Memory" in `src/Darkraise/Web/README.md`).
  The scripts, fonts and sheets of all frames have a quarter of it.
- A compressed body unpacks to at most 1 GiB or 50 times what has arrived, whichever is more, also a file to save.
- The loading rules of a Content-Security-Policy. 22 of the 30 recorded pages name such a policy, and all 30 come out with the
  same numbers as before.

On `ff1c67704b` all Windows suites and the page pictures (53245582618) are green, and so is the push run (53245582063), at its third
attempt: twice a row `remote.rekey-*` of `RemoteRowsRunTests` counted 2 key exchanges where 3 were due. This branch does not touch
them, and they failed on `feat/imaging-vertical` on 2027-01-01 too. The test is for the Remote worktree to mend.

Asked for by the owner on 2027-01-02 after that, and built:

- A page's images and fonts past 1 MiB go to temporary files while they arrive (`WebPageOptions.TemporaryFolder`,
  `WebLimits.DiskBudget`, 1 GiB); scripts, sheets and documents stay in memory. What is still arriving counts in the memory limit.
- The rest of Content-Security-Policy: events, report-only policies, reports to a server, `upgrade-insecure-requests`, hidden nonces.
- Hosts with `Strict-Transport-Security` are kept in the profile, encrypted. Revoked certificates are refused by the lists of their
  authorities, with a switch in the settings; a list that cannot be had refuses nothing. Cookie prefixes follow their draft.

On `e697eba894` the push run (53267820177) and all Windows suites with the page pictures (53267819760) are green, each at its second
attempt: `PingWatcherTests.A_ping_that_cannot_be_sent_counts_as_lost_and_the_watcher_goes_on` (Linux, a wait of three seconds) and
`GitRunnerTests.A_failed_start_returns_only_after_its_process_exits` (Windows, a folder still in use) failed once. This branch does not
touch what they test. The 31 states of the browser window were looked at in dark and light.

The merge with `master` (`d3a4d60b8d`), which had gained vertical writing, text from right to left and ruby: pages with a vertical
flow or one from the right are laid out anew at each change, all others keep what has not changed. A box with a vertical mode has
no columns, and a subgrid in another mode than its grid is an ordinary grid. The numbers of the 30 recorded pages stayed or came
closer to Chrome's. CI then found one fault, mended in `7ce1ad942c`: the painter allocated for lines that no text had.

Not checked: a NativeAOT build of the browser itself, tests in `Category=Timing`, fuzz campaigns of an hour.

Tools, outside git: scripts in `/var/tmp/claude/claude-0/s/071789503591/scratchpad` (`S` below), with copies and the reports of
the rounds in `artifacts/handoff`. They hold absolute paths to `S`, so keep that folder or change them.

- `S/run1 CHECKOUT TEXT...` builds and runs the web tests with a text in their name; `S/webshards CHECKOUT` then runs all of them
  in 24 parts, five at once (under 3 minutes; it says INCOMPLETE when it was cut off). Read the result lines, not the exit code.
- `S/full.sh` runs all of it: the web tests, the replay of the 30 pages against Chrome, the architecture checks and the window
  tests. The recordings are in `S/sites/data` alone and never enter the repository.
- All go through `S/heavy`, one job at a time; "nothing was run" means send it again.

Decided by the owner on 2027-01-01, all done:

- A task of a page's scripts may take 3 s until somebody clicks or presses a key in the page, then 1 s as before.
- `navigator.userAgent` says what the browser's requests say.
- Web fonts come before the end of phase 4. A font file is untrusted input: limits, the rules between sites, and a fuzz target.
- A page may reach into the `about:blank` frames that it made itself, and into no others.

## Open

5. Accepted: pages from local files share the cache partition `null`. No page of a web server is ever in it.
- `WebPage.GoAsync` to an entry that is not kept any more loses the page shown (`WebHistoryEntry.CanLoad` tells).
- Never run so far: the browser as a NativeAOT program, and the message boxes.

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

Left by web fonts:

- A fallback font does not raise a line with `line-height: normal` as in Chrome; it would change how every line takes its height.
- `font-kerning` has no effect and is reported; `lh` with a normal line height follows the document's default font; while a field
  is edited its text is in the host's font.
- With their own fonts the sidebars of both MDN pages and of rust-book are scrolled to another place (21 to 192 px), probably
  because a script scrolls before the fonts arrive. bbc-news: names in scripts that no font has are wider than in Chrome.
- One footer button of gitlab-docs is 5 px lower than in Chrome and mdn-array's table of compatibility 100 px; no cause found.

## Known gaps of phase 3

- A page cannot reach into the documents of its own frames (by design), and of the script rules of `Content-Security-Policy`
  only the one about code made from text is enforced.
- Missing: `WebSocket`, `EventSource`, `Worker`, `canvas`, `crypto.subtle`,
  `contentEditable`, the `src` property of `input type=image`.
- `console.log` calls an object's own `toString`. Without a list in `allow`, a frame that moved to another origin loses the
  clipboard.
- Read in the code, not shown: a form field of a `DOMParser` document may keep an old value after its attribute changed, and
  `WebView.Completed` may be raised twice.
- jQuery 3.7, axios and React 18 worked; Vue, Alpine, htmx and others were not run again since the DOM members came.
