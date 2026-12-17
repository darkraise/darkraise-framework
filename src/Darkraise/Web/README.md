# Web

`Darkraise.Web` is the webview renderer's page runtime (`docs/dforge/plans/2026-12-17-webview.md`, D4, D5, D11 and
D12): it loads a local page and the files it refers to, styles it with `Darkraise.Css`, lays it out and paints it with
`Darkraise.Layout`, and reports what it could not show. It references only the BCL, the renderer's modules,
`Darkraise.Text.Html`, the image modules and `Darkraise.IO`. Scripts do not run yet: they are found and reported.

## Pages

`WebPage.Create(WebPageOptions, IWebHost)` makes a page owned by the calling thread. Every member must be called on
that thread (`InvalidOperationException` elsewhere). `LoadAsync(path)` reads the file as the host's background work
(`IWebHost.RunBackground`) and continues through `IWebHost.Post`, so parsing, style and layout run on the owner thread
whatever context the caller awaits on; `LoadHtml(html, baseDirectory)` parses markup at once. Either then reads the
local sheets the document links and imports in the background, building the rules again until none is missing, and
completes its task with a `WebLoadResult` (loaded, or why the page file was not: "The file does not exist."). A later
load cancels an earlier one; until it completes, the page shown so far stays. `Update()` restyles, lays out and
paints what changed and returns the new `DisplayList`, or null; `ScrollBy` scrolls the page and `HitTest` finds the
element at a point. A layout pass longer than `WebLimits.LayoutTimeout` (2 s) is shown and the page stops updating.
`Dispose()` cancels the page's reads and drops every post that arrives later.

`ManualWebHost` is the host for tests: its thread is the owner thread, posts and background work wait in one queue
until `RunUntilIdle()` runs them there in order, and its clock moves only through `Advance`. A test never awaits a
page call:

```csharp
var host = new ManualWebHost();
using WebPage page = WebPage.Create(new WebPageOptions { TextMeasurer = measurer }, host);
Task<WebLoadResult> load = page.LoadAsync(path);
host.RunUntilIdle();
DisplayList? frame = page.Update();
var rows = new List<string>();
foreach (PageReportItem item in page.Report.Items)
    rows.Add($"{item.Kind}\t{item.Message}\t{item.Location}\t{item.Count}");
```

## Resources

A reference (`href`, `src`, `url()`) resolves as a browser resolves it from a `file:` page: against the page's folder,
or the folder of the sheet that holds it, with backslashes as slashes, the query and fragment dropped and escapes
decoded. `http`, `https`, `ftp`, `ws`, `wss` and scheme-relative `//host` references are never requested (network
access is off); any other scheme but `file` and `data`, and `file://host/`, is refused. The page asks its
`IResourceLoader` only for an absolute local path or a `data:` URI, so a host's loader is never asked for the network.

The default loader reads local files and `data:` URIs, read-only, up to `WebLimits.MaxResourceBytes` (256 MiB). It
refuses UNC paths, `\\?\` and `\\.\` device paths, DOS device names (`CON`, `PRN`, `AUX`, `NUL`, `COM1`-`COM9`,
`LPT1`-`LPT9`, with any extension, in any folder), paths under `/dev`, `/proc` and `/sys`, folders, files on network drives (Windows), and any path one of
whose components is a link (junction or symbolic link) resolving to any of these; the path rules apply on every system.
A FIFO or device file elsewhere is not detected (core has no native calls): its read can block a
background thread indefinitely.

## Report

`WebPage.Report` lists what the loaded page could not show as a browser would (D4), deduplicated by kind and message
with a count and the first location (`file:line:column`). `NotShown` items change what the page looks like:
unsupported CSS, unsupported elements (`iframe`, `video`, `audio` with controls, `canvas`, `object`, `embed`, `math`),
blocked network references, missing or refused files, scripts and event handler attributes not run, and limits
reached. `Ignored` items are read and have no visible effect: transitions, `will-change`, vendor-prefixed duplicates,
`@page`, `@media print`. `ReportClassification` holds each issue's badge (`Css`, `Html`, `Network`, `File`, `Script`,
`Limit`) and message; the ignored properties are `CssProperties.Ignored`. Items of the document's own elements come
first in document order, then the style sheets', then layout's. `@font-face` files are not loaded: a network one is
reported blocked, a local one not supported, and the text falls back to the measurer's fonts.
