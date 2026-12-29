# Webview expansion: what Blood Browser teaches

**Written 2026-12-28.** Worktree `../darkraise-framework-webview`, branch `feat/webview-expansion`, stacked on
`feat/webview-scripting` (finished, waits for the owner's merge; `2026-12-17-webview.verify-b.md`).
**Asked:** learn from https://github.com/context-dot-dev/blood-browser (MIT), rewrite what is useful in C# for
NativeAOT, and improve, polish and expand the webview module with that finished product as the reference.
**Reference:** commit `ef2765964967ce34745582acf925c500c9da57cf`.
**Evidence:** six readers compared the two by area, three others checked every claim against our code: 77 gaps, one
refuted. The order below follows value to self-contained pages an AI writes, weighed with counts over 85 and 106 local
HTML files (a small sample of two projects, not a measure of the web).

## Rules

- No network, no third-party dependency, NativeAOT, and the layering of the first plan's D1 hold.
- Code that follows the reference's own algorithm closely is named in `THIRD-PARTY-NOTICES.md`.
- Expected values come from Chrome or Node, never from our own output.
- Everything a page can make grow or loop is counted by the existing limits (`Heap.Step`, `Heap.Allocate`, `CssLimits`,
  `LayoutLimits`).
- Tests and gates stay light (first plan, D17). CI runs once, at the end.

## Wave 1: what stops or blanks a page today

| Lane | Items |
|---|---|
| Scripts | logical assignment, numeric separators, class fields, private names, static blocks, tagged templates, inline `type=module` scripts without imports, `Reflect`, `WeakSet`, `WeakRef` |
| Styles | `@layer` with `revert-layer`; no restyle or layout for a pointer state no rule reads; no layout for a paint-only change; `attr()`, counters and `quotes` in generated content; polar `color-mix()` |
| Page | `history`, `IntersectionObserver`, `ResizeObserver`, `URL`, `URLSearchParams`, `AbortController`, `CSS.escape`/`supports`, `requestIdleCallback`, `crypto.randomUUID`, `[popover]` hidden by the user agent sheet |
| Drawing | SVG properties set by a style sheet, SVG text, `<use>` of another svg's symbols, `background-clip: text`, underlines that skip descenders, `title` tooltips |

## Wave 2: common polish

`Intl.DateTimeFormat`, `PluralRules` and `RelativeTimeFormat`; generators; `MutationObserver`; `:placeholder-shown`,
`:required`, `:invalid` and the other validity classes; transitions and animations that run, with their events; `filter`,
`mask-image`, `backdrop-filter`; `text-wrap: balance`; `table-layout: fixed`; popover API; `Blob`, object URLs and
`a[download]` (writes files: the owner decides); smooth scrolling; find in page.

## Wave 3: tools and checks

A portable command that runs a page on Linux and prints its boxes, text, Markdown and script results; random layouts
compared with Chrome and shrunk; html5lib-tests; a feature-filtered part of test262.

## Wave 4: the owner's answers of 2026-12-29

The owner allowed the merge into `master`, allowed pages to save files, and asked to resolve the decisions of
`2026-12-17-webview.verify-b.md`. By its numbers:

| # | Decision | Resolved as |
|---|---|---|
| 1 | Merge | `origin/master` joined first, then `master` |
| 2 | Gate 14 | `master`'s nightly is red in the imaging conformance corpus alone, which this module does not touch |
| 3 | Features | waves 1 to 3 built most; wave 4: saving files, `FormData`, `print`, `open`, `elementFromPoint`, `float`, small capitals, `@container` |
| 4 | `confirm`, `getSelection` | built, `prompt` too; `history` and `URLSearchParams` exist |
| 5 | `@font-face` files | go on being reported: a page's font would be parsed by the system's native code |
| 6 | `structuredClone` of a cycle | follows Chrome |
| 7 | Input methods | the owner's to try, in a real window |
| 8 | `Darkraise.Text.Unicode` in `Scripting` | kept |
| 9 | CI limits | `data-aot` 15 minutes, as `tools` and `aot-framework` have |
| 10 | Live editor on a scroll | follows its field while the whole field shows, instead of closing |

A page saves a file only through its host, just after the user clicked or pressed a key: the host names the place, in
`WebView` with the system's save dialog, and the page never learns the path or whether it was saved.

## Later, or not at all

One programme of its own: a software painter in core (raster surface, font matching), which gives `canvas` 2D and PNGs on
Linux. `Proxy`, typed arrays, incremental relayout and hidden classes wait for a page that
needs them. Custom elements, PDF output, multi-column, subgrid, BigInt, an MCP server and networking are left out.

## Log

- 2026-12-28: `master` merged into `feat/webview-scripting` (c5d0d0d87a).
- 2026-12-29: wave 1 merged from its four lanes (b795b77897). The whole webview trait passes, 4,862 tests, as do the control's
  556 tests that run on Linux and the guards. Not run: Windows, NativeAOT, the pixel comparison, CI; so no output of Direct2D
  or DirectWrite for the drawing lane has been seen. Left out: module files, `showPopover`, `textPath` and `textLength`,
  typed `attr()`, non-decimal counter styles beyond those the README lists.
- 2026-12-29: wave 2 starts in four lanes. `Blob`, object URLs and `a[download]` wait for the owner.
- 2026-12-29: wave 2 merged from its four lanes (3a79a95a4a), with the fixes of a review of its limits. The whole webview
  trait passes, 5,476 tests, also with Persian number formats; so do the control's 582 tests that run on Linux and the
  guards. 31 `Direct2D_*` tests of filters, blend modes and masks have never run: they need Windows. Left out:
  `element.animate()`, `@starting-style`, custom properties in keyframes, `filter: url()`, luminance masks, SVG masks other
  than plain white shapes. The find bar has not been seen in a window.
- 2026-12-29: wave 3 starts in two lanes: the page command with the layout comparison, and the two conformance suites.
- 2026-12-29: wave 3 merged from its two lanes (557ae54ca5): `darkraise-webpage`, the layout comparison, html5lib-tests and
  test262. The whole webview trait passes, 5,650 tests, and 1,041 of the HTML parser's; the control's 583 tests that run on
  Linux and the guards pass; the command publishes with NativeAOT and runs. test262: 187 of about 32,000 files fail, listed
  with their reasons. The comparison still finds a difference from Chrome in about one random document in ten; the causes known
  are in `Layout/README.md`. Fixed after the merge: a CDATA section after text that opens a formatting element again, scripts
  the writer refused or cut wrongly, and stray table parts nested so deep that layout ran out of stack.
- 2026-12-29: CI on 8c3566c455: the push run is green; in the Windows dispatch (52402182955) the core, Win32UI and editor
  suites pass. That dispatch ends as cancelled: `data-aot (sqlserver-2025)` ran past its 12 minutes after all its steps had
  succeeded; the same job passed in the push run. The pixel comparison (52 of 52 variants) and the captures ran one commit set
  earlier, on 3259f6f0c8. The first runs found a Windows-only address error (`c|/x`), a script checked out with CRLF, a date
  test bound to Node's time zone data and a missing entry in the internals guard; all fixed.
- 2026-12-29: `origin/master` merged in; its changes to the nine C# files in conflict were formatting alone. Wave 4 starts.
- 2026-12-29: wave 4 built in five lanes (files, window, layout, query, editor), each reviewed by a second agent, and merged.
  Fixed after the merge, from the security reviews of its commits: boxes beside floats laid out twice at each level of
  nesting (18 levels stopped a page, 200 now take a second), the small capitals' font looked up for every text, more Windows
  shell file names refused, saved files marked as from the web, and the save dialog no longer answered by a held key. The
  webview trait passes, 6,263 tests.
- 2026-12-29: a page that stopped (LayoutTimeout) before its view had a size stayed blank for good; it now goes on once the
  view has one. Most likely what left the demo's effects view blank in one capture run (52442103414), which five later runs
  did not repeat. CI on 2d9c4fc7d4: the push run (52460095557) and the Windows dispatch (52460101318: core, Win32UI,
  editor and data suites, pixel comparison, captures looked at in dark and light) are green. Never tried by hand on Windows:
  the save, `confirm` and `prompt` dialogs, and Japanese, Chinese and Korean typing.
- 2026-12-29: the script engine made faster on `feat/webview-js-speed` (04dd62c380), native, against the build before:
  property access 2.8 times, loops, calls, sorting and callbacks 1.6 to 2.3, strings and classes 1.3, filling a `Map` with
  objects 1.2. Node without its JIT is still 1.5 to 6 times faster. The clock is read at loops, calls, returns, throws,
  suspensions and after what may take long, no longer by counting every instruction. 6,310 webview tests pass and the push
  run (52479093579) is green; the Windows suites were not run again. Next, if wanted: cheaper objects and functions.
- 2026-12-29: hot functions run as trees made from their instructions, and objects made alike share their keys
  (`Scripting/README.md`). Native, best of two, against the engine before this step: property access 2.1 times, objects, loops
  and arrays 1.9 to 2.0, calls and classes 1.7, sieve 1.6, sorting numbers and callbacks 1.4, recursion 1.3, sorting objects
  1.2, strings unchanged. Node 24 without its JIT is still 1.2 to 4.3 times faster, and with it 3 to 80 times: closing that
  needs machine code made at run time. Fixed on the way: `NativeStack.Has(0)` said yes on a thread that had never
  checked, so recursion through a getter could overflow a small stack. 6,383 webview tests pass with every function on
  blocks and with the normal setting under Persian number formats.
