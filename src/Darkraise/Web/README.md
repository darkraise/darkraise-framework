# Web

`Darkraise.Web` is the webview renderer's page runtime (`docs/dforge/plans/2026-12-17-webview.md`, D4, D5, D11,
D12 and D13): it loads a local page and the files it refers to, styles it with `Darkraise.Css`, lays it out and paints it with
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

## Images

`WebPage.Images` (a `WebImageStore`) holds the page's images. While the page loads, each `img` and `input type=image`
source is read once in the background for its header, which gives layout its natural size (width and height swapped
for EXIF orientations 5-8); the load completes when the sheets and the headers are read. Pixels are decoded only once
a display list draws the image, as background work, at most two at a time: converted to sRGB 8-bit BGRA with
premultiplied alpha (`DecodeToProfile`), turned upright, and downsized to the drawn size when that is at most half the
natural size (decoded again at a larger size when the drawn size grows). Until its pixels arrive an image is drawn
empty, as Chrome draws it. `StateOf(item)` says where an `ImageItem` stands (`Loading`, `Shown`, `Broken`,
`NotShown`) and `FrameOf(item)` gives its current `WebImageFrame`, whose `Version` changes with its pixels; the pixels
belong to the page and are read on the owner thread before its next post. Animated GIF, WebP and PNG play on the
host's clock from the moment their frames arrive (a delay of 10 ms or less shows for 100 ms, as in Chrome);
`NextFrameAt` says when a drawn animation next changes, and `Update()` repaints when it has.

Limits (`WebLimits`, each reported): an image of more than `MaxImagePixels` (64 Mi pixels, 256 MiB of BGRA) is laid
out at its size and drawn empty; decoded pixels are held under `ImageMemoryBudget` (512 MiB), each decode's full size
reserved before it starts, with images the latest display list did not draw evicted first, least recently drawn
first; an image that still does not fit is drawn empty until room is made; an animation whose frames pass
`MaxAnimationBytes` (256 MiB) shows its first frame.

SVG files and inline `svg` elements are drawn by `WebPageOptions.SvgRasterizer` (none by default: SVG is laid out,
drawn empty and reported). Before an SVG reaches it, the DOCTYPE (its entities included), processing instructions,
comments, `@import` in `style` elements and every `href`, `xlink:href` and `url()` that is neither a `#fragment` nor a
`data:` URI are removed and reported; a `data:` URI holding SVG is sanitized the same way, at most four documents
deep. An inline `svg` is written as an SVG document at its content box's size, each element's computed `fill`,
`stroke`, `stroke-width`, `opacity` and `color` written as presentation attributes (so the page's style sheets reach
the rasterizer), SVG's mixed-case names restored, and `style`, `script`, `foreignObject` and `text` left out (SVG text
is reported); it is drawn again when its serialization changes. `background-image: url()` is not drawn yet and is
reported.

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
