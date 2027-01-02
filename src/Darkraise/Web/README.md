# Web

`Darkraise.Web` is the webview renderer's page runtime (`docs/dforge/plans/2026-12-17-webview.md`, D4, D5, D11,
D12 and D13): it loads a page, a local file or one of a web server, and the files it refers to, styles it with `Darkraise.Css`, lays it out and paints it with
`Darkraise.Layout`, and reports what it could not show. It references only the BCL, the renderer's modules,
`Darkraise.Text.Html`, the image modules, `Darkraise.Scripting` and `Darkraise.IO`, and `Darkraise.Text.Fonts` and `Darkraise.Text.Shaping` for the fonts of a page. Classic scripts and modules run, with the DOM of
[Scripts](#scripts) and the events of [Events](#events).

## Pages

`WebPage.Create(WebPageOptions, IWebHost)` makes a page owned by the calling thread. Every member must be called on
that thread (`InvalidOperationException` elsewhere). `LoadAsync(path)` reads the file as the host's background work
(`IWebHost.RunBackground`) and continues through `IWebHost.Post`, so parsing, style and layout run on the owner thread
whatever context the caller awaits on; `LoadHtml(html, baseDirectory)` parses markup at once. Either then reads the
local sheets the document links and imports in the background, building the rules again until none is missing, and
completes its task, for a page of the web sooner (§A page appears early), with a `WebLoadResult` (loaded, or why the page file was not: "The file does not exist."). A later
load cancels an earlier one; until it completes, the page shown so far stays. Markup is parsed with
`HtmlParserOptions.BrowserLineBreaks`: a CR LF or a lone CR is a line feed, and the one after `<pre>` is dropped. Where scripts run, what a `noscript`
holds is its text and no element of it is made. A byte order mark is not part of the page. `Update()` restyles, lays out and paints what changed and returns the new
`DisplayList`, or null; `ScrollBy` scrolls the page, `ScrollTo` puts the page or a scroll container at an offset, and
`HitTest` finds the element at a point. `Title` is the document's title, its first 4,096 characters, `HoveredTitle` the text for a tooltip beside the pointer, and `Images.IsDecoding` says whether an image
is still being decoded, which a host capturing the page waits out. A pass of style and layout, or of painting, that
takes `WebLimits.LayoutTimeout` (2 s) is ended there, because selectors such as `:has()` can cost the square of the
document's size, and the page stops updating: what it showed before stays on screen. A layout ended after it took over boxes of the last one took that with it, so the page is laid out anew,
once more in at most `LayoutTimeout`. When there was nothing yet, or that is too slow too, the page
shows a part of itself, the elements styled in time and as many of their boxes as are laid out in at most as long
again. A page that stopped while its view had no size yet (a side of 1 or less) goes on once `SetViewport` gives it
one. A pass that a script forces ends with its task when that is sooner, and is done again later; what a script's call
makes the page work out between passes (a hit test, the shapes of a drawing) is a part of its task. What a pass keeps
is limited too (`src/Darkraise/Layout/README.md` §Limits): past a limit the rest of the page is reported and left out,
and the page goes on. A page has at most 1,024 style sheets, or 32 Mi characters of them, at a time: those no link or
`@import` names any more are given back for others, and the rest are reported and left out. `Unload()` takes the page
away again. `Dispose()` cancels the page's reads and drops every post that arrives later.

`ManualWebHost` is the host for tests: its thread is the owner thread, posts and background work wait in one queue
until `RunUntilIdle()` runs them there in order, and its clock moves only through `Advance` and, for a test of
deadlines, by `AdvancePerCheck` at each reading. A test never awaits a page call:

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
decoded; from the page's drive where it starts with a slash, and from its own where it names one (`file:///C:/x`,
`file://C:/x`, `/C:/x`). Without a network `http`, `https`, `ftp`, `ws`, `wss` and scheme-relative `//host` references are never requested; any other scheme but `file` and `data`, and `file://host/`, is refused; a `blob:` address names only what the page itself made (Scripts). The page asks its
`IResourceLoader` only for an absolute local path or a `data:` URI, so a host's loader is never asked for the network.

The default loader reads local files and `data:` URIs, read-only, up to `WebLimits.MaxResourceBytes` (256 MiB). It
refuses UNC paths, `\\?\`, `\\.\` and `\??\` device paths, DOS device names (`CON`, `PRN`, `AUX`, `NUL`, `COM1`-`COM9`,
`LPT1`-`LPT9`, with any extension, in any folder), paths under `/dev`, `/proc` and `/sys`, folders, files on network
drives (Windows), and any path one of whose components is a link (junction or symbolic link) resolving to any of these;
a volume mounted in a folder is read. The path rules apply on every system.
A FIFO or device file elsewhere is not detected (core has no native calls): its read can block a
background thread indefinitely.

With `WebPageOptions.Network` set, a local page takes its files from web servers too, as in Chrome, and `PageIdentity` holds
what every kind of page starts its addresses from: its own address or folder, or its first `<base href>`, also when a script
changes that. Without a network a base on the web is passed over, so that a page saved with one finds its files. An image and a
linked style sheet start from what that was when a script or the markup named them. A page of a web server reads nothing of this computer: a `file:` reference is refused, and its loader is asked
for `data:` alone. `PageFiles` reads the parts of a page: while it loads each web address is asked for once, 24 at a time and at
most 16 of them for anything but style sheets and scripts, which go first. An image's file is kept until its pixels are read
from it, in memory up to `WebLimits.ImageMemoryBudget`, and after that up to a quarter of it. Large images and fonts are on the disk ("Files on the disk"). Once the page has loaded, a script that is
named again and a part that failed are asked for again. A style sheet asks for its parts in its own name: the referrer is its
address, by its own `Referrer-Policy`. Style sheets must be `text/css` (in quirks mode any type
from the page's own origin), scripts must not be an image, a sound, a video or CSV, and under `nosniff` must say that they are
scripts. The page's `onerror` hears of an error in a script of another origin, also one that an own address led to, as `Script error.`
alone, while the report has it whole. An element with `crossorigin` has its file asked for with the other server's leave (`CorsFetch`): a sheet,
a script or an image that the server does not let the page read fails, and one that it does is as the page's own to `onerror` and to
`integrity`. That holds for scripts and style sheets: the file has to have the hash, and without `crossorigin` one of another
origin fails, since the page may not learn what it holds. Neither counts with a status that is an error, while an image does. The text of a sheet or script is in the encoding
its server names, else in the document's. References in a sheet start from the address that answered.

## Navigation

`LoadAsync(WebNavigation)` goes to a web address or a local file. What is a page is Chrome's choice: HTML and XHTML (read by
the HTML parser), text, JSON, scripts, style sheets and XML as plain text, and an image alone; an answer without a type, and
`text/plain`, is judged by its first bytes. Every other type, and a `Content-Disposition` that is not `inline`, ends the load
with `ResourceFailure.Download` and leaves the unread answer in `WebLoadResult.Download`, which the host saves and disposes.
204, 205 and an error without a body show nothing: `ResourceFailure.Network` with `NetworkFailure.None` and the status. An
error with a body is a page. The page shown stays until the new one is there. The encoding is that of the byte order mark, the
server, a `meta` within the first 1,024 bytes or the head (`DeclaredCharset`), else UTF-8 where the bytes are that and
windows-1252 where not, by the names of the Encoding standard (`PageText`). `Address` and `Origin` say what is shown. An address that differs from
it in the fragment alone scrolls.

A page never loads another by itself: `NavigationRequested` gives the host a `WebNavigation` with the initiator and the
referrer, and the host passes it to `LoadAsync`. The referrer follows `Referrer-Policy`, `meta name=referrer`,
`referrerpolicy` of links, `link` elements, scripts and images, and `rel=noreferrer`; the network cuts it once more, so that `unsafe-url` and
`no-referrer-when-downgrade` act as the default does. A redirect only takes away from what was sent before it. A link with `download` to the page's own origin gives a navigation with a
`DownloadName`, whose load ends with a file to save, unless a redirect led to another origin, also on the way back to the own one
(`NetworkResponse.HasLeftOrigin`): then the name does not count. With a network, `target` and `<base target>` ask
for a new window, a script leaves the page without the user's doing (a new window still needs it), and `<meta
http-equiv=refresh>` and the `Refresh` header lead on when they are due, through `NextWake`. `ReplacesEntry` is set for
`location.replace`, a refresh within a second, a reload, a link to the page's own address and a script's navigation before the page has loaded.

What the user began goes first, as in Chrome: while such a load is under way (one without an initiator, or one that a click or a
key press led to), a script's navigation, form or step in the history and a refresh lead nowhere, unless the user has done
something on the page since.

`PageDestination` is the one rule for what leaves a page as an address, for links, forms and scripts: what was read as an address
and is one of the web, a local file, or one of another program (`mailto:`), written as a browser writes it. The text of the page
never leaves, but as `WebNavigationEventArgs.Href`, which is to be shown. With a network the rest is refused and reported: no address, `data:`, a file
of another computer and, from a web page, every file, also one that a script's `history.back()` would lead to: the user's own Back
does. A scheme of one letter is a drive to the system, and so a file. An address of another program is escaped as Chrome escapes it
(`WebAddress.ToProgramString`: quotes, spaces, backslashes, brackets and bars in every part, and a `%` that begins no escape), because it may end in a command line. It
needs a click or a key press, which it uses up. The spaces and controls that the URL standard takes off an address are taken off
everywhere (`WebAddress.Unbroken`), and no other space. A `base` element that nothing can be relative to (`mailto:x`) does
not count. Everything a page leads to, a script's step in the history too, goes in the page's own name (`Initiator`), `IsUsers` says whether the user's click or key led there, and a script's link, form or
address counts as it was at the call.

`UserAct` is what the user did last, a button or a key going down or a load that the host began, and what the page has had for it:
one address of another program, one file to save, one question whether a form is sent again. Letting the button go and holding the
key are the same act, whichever way the page takes: a link, a form, a script, or a server that answers with a file. A page may have
one file and one such question before any act. `WebNavigation` carries the act along, so that a load counts for the one that led to
it, also in another `WebPage`. A file past the first ends its load with `ResourceFailure.Download` and no answer, and a line in the
report; `WebLoadResult.IsDownloadOfUser` tells the host whether the user led to the one it gets.

### History

The history is the `WebPage`'s: one list (`History`, `HistoryIndex`, 50 entries at most) for its whole life, of documents and of
the places that fragments and `pushState` made in them. `GoAsync(by)` goes through it, 0 loads the page shown again, and a
script's `history.back()` into another document raises `NavigationRequested` with a navigation that does the same. A place in the
document shown needs no load: `popstate` and `hashchange` tell of it. Any other loads its document with the network's kept
answer (`PreferKept`) and brings back `history.state`, unless `scrollRestoration` is `manual` the scroll position, and the
fragment as `:target`; a page that its scripts make longer is scrolled on until it has loaded or something else scrolls it.
What a script gave an entry is kept as data (`ClonedData`), because the engine that made it is gone by then. Fields have what
they were left with before the scripts run (`WebPage.KeptFields.cs`), but for passwords, also in a field that a script gave
another type since, `autocomplete=off` and pages with `Cache-Control: no-store`. When the address leads to another origin than
it did, that page gets nothing of this and an entry of its own (`HistoryDocument.IsOf`). The scroll positions of boxes in the page are not brought back, as in Chrome without its page cache.

`BackOffset` and `ForwardOffset` are what a Back and a Forward button give `GoAsync`: they pass over entries that a page left by
itself, by a script or a refresh, before the user did anything on it, so that no page can hold the user. `GoAsync` with another
number and a script's `history.back()` go exactly where they say.

`NavigationTo(by)` gives what loads an entry in another `WebPage`, for a host that makes its page anew with other options: who
led to it, what a form sent and what was left there go along, as a copy. It gives nothing, and the host is not asked, for an entry
that is not kept any more (`WebHistoryEntry.CanLoad`).

- The same address again takes the place of its entry; with `Revalidate` or `Reload` it is a reload, which keeps the entry with
  its state and place, as `location.reload()` does.
- A page that a form was sent for with POST is asked for again only if `IWebHost.ConfirmResend` says so; otherwise the task is
  cancelled. The page itself gets the question asked once for each act of the user, the host each time. A redirect to a GET (`NetworkResponse.Method`) ends that.
- A load that failed has an entry, and the page before is one step back; a file to save, an answer without content and a load
  that was stopped have none.
- Forms, fields, states and markup are kept up to `WebLimits.MaxResourceBytes` together: past it the farthest entries lose theirs, and
  such a form or markup is not loaded again.
- Without a network a script sees the entries of its own document and cannot leave it; the host goes anywhere.

### Progress

`Progress` says how far a load is (`Waiting`, `Receiving` with the bytes, `LoadingFiles` with the files asked for and read), and
`ProgressChanged` tells of it at most once in 16 ms, through a post or `NextWake`. `StopLoading()` ends it: before the document
has arrived the page shown stays and the task is cancelled; after that the page is shown with the files it has. It ends the
requests of the page's scripts too, whose promises reject, and so does a script's `stop()`.

A page that another one replaces, or that is unloaded or disposed of, tells its scripts first (`WebPage.Leaving.cs`): `pagehide`,
`visibilitychange` with a `visibilityState` of `hidden`, and `unload`, together in about 250 ms: the time is looked at between two
of them, and each handler has the task's own deadline. A load or an activation that such a handler asks for is refused. Its
requests end after that, but for beacons and those with `keepalive`. Before another page is loaded in its place, its scripts and
those of its frames hear `beforeunload`. One that wants to keep the user, who has clicked or pressed a key in the page before, has the
host ask (`IWebHost.ConfirmLeave`), once for each act; `LoadAsync` is cancelled when the user stays. A host that closes a page does not ask.
While a question or a message of the page is open, whose box may run the window's messages, nobody is asked anything else (`WebPage.Ask`): another
load is cancelled, a script's `alert`, `confirm` and `prompt` are answered as if closed, and `print()` is refused.

### A page appears early

A page of the web is shown, and `LoadAsync` ends, once its document has arrived and the style sheets that its head names are read
with their imports, or `WebLimits.SheetTimeout` (3 s) after the document, which `NextWake` asks for. A page of a local file, one
without a network and an image that is the whole page are shown once, when all their files are there. The rest of an early page
arrives in the page shown (`WebPage.Arrival.cs`): `Progress` goes on, `StopLoading()` ends it and keeps the page, and
`IsComplete` with `Completed` tells when nothing is on its way and the `load` event was sent, which a host that captures the page
waits for. A refresh counts from then. While another load is under way the page's own files go on, and `Progress` is the load's.

- **Sheets** that come later restyle the page, each as it comes. One that a script put there, a preload or a sheet for another
  medium holds up nothing.
- **Scripts** (`WebPage.DocumentScripts.cs`) run in the turns of `Update`, those that are there already before the first frame: a
  classic one once it is read, those before it have run and the sheets that the markup names before it are read with their
  imports; `async` as soon as it is read and those before it have run, since a parser has not met it sooner; deferred ones and modules in order after the classic ones and once all sheets of
  the markup are read; then `DOMContentLoaded`. A turn takes 8 ms, or as much more as the last layout took, 1 s at most. The
  element of a file hears `load` or `error`. A slow script holds only those behind it: timers, events and what the user does go
  on. A text of 16 Ki characters or more is read into code as background work, two at a time (`ScriptCode`), with the time and
  the memory of one task.
- **Images**, frames and sheets of the markup tell of themselves as they come, but never before the classic scripts that stand
  before their element have run, which may define what its `onload` or `onerror` calls. On a page that is slow to lay
  out several share a layout. What gets its size above the view does not move what the user reads (`WebPage.Anchor.cs`): the
  first element that begins in the view keeps its place, when images and sheets arrive and not when a script changes the page.
- What the user typed, scrolled, selected or focused stays, for the document stays the same.

## Frames

With a network, an `iframe` shows a page of its own: a child `WebPage` that the page around it owns, with its own document, script
engine and origin (`WebPage.Frames.cs`). Without one it stays an unsupported element of the report. At most 30 frames are in a window, 3
deep; the others are an empty box and an item of the report.

- **What it shows** - `srcdoc`, `src` (addresses of the web, `data:`, and `blob:` of the page) or nothing, `about:blank`. Markup of `srcdoc` and
  of a `blob:` has the origin, the base address and the cookies of the page, that of `data:` an origin of its own. A frame that cannot be shown says why in its box and in
  the report. The element hears `load` in each case, and the page's own `load` waits for the frames, but for lazy ones
  (`loading=lazy`), which are loaded when their box is 1,250 px from the view. A frame that is taken out of the document ends, and begins anew when it
  is put in again.
- **Box** - A replaced element of 300 by 150 px without a size of its own (`src/Darkraise/Layout/README.md`); its content box is the
  frame's viewport. `Update()` gives one `DisplayList`: a `PushScrollItem` of the `iframe` with a transform and the frame's items, so that a painter needs
  nothing for frames. An `ImageItem` knows the store that has its picture. Printed pages have what the frames show.
- **Time and memory** - The frames of a window have together what the scripts of one page have: past it they are held, and the one that took the
  most is stopped, with a sentence in its box, and so is one whose scripts were stopped for their memory. One update gives them a quarter of `LayoutTimeout`, the next goes on with the others. Their scripts
  hold together at most `ScriptLimits.MaxLiveBytes`, one of them half of that; a layout has half the time, and pictures a sixteenth of the memory. All of it counts with the window's ("Memory").
  Their documents hold together the nodes and the markup that one page may (1,000,000 nodes): a frame that finds nothing left says so in its box. Markup that a page gives a
  frame is read one frame after the other, and after a tenth of a second the window has its turn.
- **Input** - The pointer is a frame's when it is over its content box, and until the button is up when that went down there. Wheel and scroll keys that a
  frame does not use scroll the page around it. Tab goes through a frame. `FocusedField`, `SelectedText`, `Cursor`, `HoveredLink` and `HoveredTitle` are the frame's where
  it has the focus or the pointer. The host's field editor lies over a frame's field only where the whole field is seen, and the list of a `select` opens only there. `Find` looks into every frame that has a box, after
  the page around it, and shows a match in all pages around it.
- **Windows** - Pages know each other's windows by `contentWindow`, `parent`, `top` and `window[name]`, whatever their origins: `postMessage` with the origin checked,
  `closed`, `length`, `location` to be set, and nothing else (a `SecurityError`), but for the blank frames that a page made (next). A message takes the ports of a `MessageChannel` along (below). `contentDocument` is null also for a page of the same origin that was loaded. 1,000 messages or 64 MiB
  of them wait for a page at most.
- **Blank frames** (`WebPage.BlankFrames.cs`, `DomBindings.Kin.cs`) - A page reaches into a frame that it made itself and that shows nothing yet: the element stands
  in its document, has no `src` or `about:blank`, and nobody but the page, or the blank document there, led the frame anywhere. Neither the page nor the frame is in a sandbox without
  `allow-same-origin` or `allow-scripts`. `contentWindow` and `contentDocument` are then its window and document, to read, change, call and write anew (`document.open`, `write`, `close`), scripts
  put there run there, and it has its `parent` and `frameElement`. Its document is made when a script first asks for it, with an engine that shares the page's agent (Scripting,
  "Engines whose scripts share objects"): one deadline, one heap, one share of the time. Its identity is the page's, so it has no right that the page lacks. A node that goes from one
  document to the other is its bindings' from then on. The right ends when the frame goes anywhere else: the window object then refuses as any other's, and a node, a function or a timer
  kept from before belongs to a document that is no longer shown. 30 frames may be taken out in one task before new ones stay empty.
- **History** - What a frame shows next takes the place of what it showed: the window's Back leaves the page and never goes through a frame, unlike in
  Chrome. A page that the user comes back to has its frames as its markup names them. `pushState` in a frame makes entries of the frame alone.

What a frame may do beyond its box is decided in `WebPage.FrameRights.cs`:

| What | A frame |
|---|---|
| Lead the window elsewhere, open another, ask for a program, save a file | after a click or key press in the frame; one act is one for the whole window |
| Lead another frame | when that is inside of it, or is held by a page of its origin |
| `javascript:` for another window | never |
| `alert`, `confirm`, `prompt` | when it is of the origin of the window's page |
| Clipboard | when it is of the origin of the page around it, or that page's `allow` gives `clipboard-write` to the origin that the frame shows now (`FramePolicy`); every page further out has to have the clipboard too |
| `print()`, asking to send a form again | never |
| The focus | when it has it already, after an act in it, or of the window's origin |
| Cookies | with the page of the window in mind (`NetworkInitiator`): of another site only `SameSite=None` |
| Storage and cache | apart for each site of the window, the cache also for each site that is framed; `localStorage`, `sessionStorage` and `document.cookie` throw a `SecurityError` in an opaque origin |
| Files of this computer | never in a page of the web |
| The local network | never from a page of the internet, as for its other requests |
| Its server's say | `X-Frame-Options`, or `frame-ancestors` of a Content-Security-Policy, for every page around it |

`sandbox` takes away what it does not allow, also from frames inside and from windows that are opened, but for `allow-popups-to-escape-sandbox`: scripts, the
origin, forms, popups, the window, programs, message boxes and downloads (`SandboxAllows`). It stays when the page is loaded again or comes back from
the history, and with a window that was opened from it until the user goes elsewhere. A server puts its own page in one with the `sandbox`
directive of a Content-Security-Policy, in a frame or in the window.

## Content-Security-Policy

A page of the web loads, runs, styles and sends what its policies allow (CSP 3): each `Content-Security-Policy` header, each part of one between
commas, and each `meta` element of the head with one, from its place on. Every policy has to allow it. One of a
`Content-Security-Policy-Report-Only` header blocks nothing, and what goes against it is told all the same; `frame-ancestors`, `sandbox` and
`report-uri` count in a header alone. A frame whose markup the page gives (`srcdoc`, `blob:`,
`data:`, `about:blank`) has the page's policies, with the page's address as `'self'`. A page opened from a file or given as markup has none.

| Directive | Holds |
|---|---|
| `script-src-elem`, else `script-src` | the files and texts of scripts, modules and what they import, `javascript:` addresses, preloads |
| `script-src-attr`, else `script-src` | `on…` attributes |
| `style-src-elem`, else `style-src` | linked and imported sheets, `style` elements |
| `style-src-attr`, else `style-src` | `style` attributes of the markup, of `setAttribute` and of `innerHTML`; not what a script sets through `element.style` or a `CSSStyleSheet` |
| `img-src` | images, those of sheets, SVG files that `use` names, the icon |
| `font-src` | `@font-face` and `FontFace` |
| `connect-src` | `fetch`, `XMLHttpRequest`, `sendBeacon` (which returns true all the same, as in Chrome), JSON modules |
| `frame-src`, else `child-src` | where a frame goes, whoever sends it there |
| `object-src` | the image of an `object` |
| `default-src` | each of these that the policy does not name |
| `base-uri` | the `base` element; one that is refused moves nothing |
| `form-action` | where a form is sent, its redirects, and both again when it is sent again from the history or by a reload |

`SourceList` reads the sources and matches addresses, for `frame-ancestors` too: schemes, hosts with `*.`, ports, paths, nonces, hashes,
`'strict-dynamic'` and `'unsafe-hashes'`. A page finds out which redirects its files take through `NetworkRequest.MayRedirectTo`: the network
asks it before each step, whose path does not count, and ends the request with `RefusedRedirect` when it says no. While the page loads, those who name an address share its one request whatever each
is held to: a redirect is followed that one of them allows, and each has the file when its own policies allow every step.

`ContentGuard` of the page's identity knows which policies stand before an element, and holds what it names to them through a `LoadGate`. What a
policy refuses is as a file that could not be read: the element hears `error`, a request fails with a `TypeError`. A script, style or
handler of the markup that is refused is left out without an event. The report tells of each address once, with the directive.
A policy changes nothing of what stands before it: a style, a link and a handler stay as they were decided, whenever the handler's event comes.
A module script with a `src` has to be allowed itself, also when a preload or an import brought the module before; one that is refused to an
element or an import is asked for again when another names it. The hash of a `javascript:` address is that of the whole address, escapes included.
A policy that a script's `meta` element gives holds the images and frames of the markup behind that script too, though they were asked for
ahead: an image that the markup names before the script as well is there already, and stays.
A list with more than 1,000 sources, and each policy of a page after the 63rd or beyond 64 Ki characters of all, lets nothing through. Of those
that only report, the ones after the 16th or beyond 64 Ki characters do not count.

A nonce counts for no element whose tag gave an attribute twice, and for no script with `<script`, `<style` or `<link` in an attribute. Where a
policy came with a header, the nonce of an element that is in the page is out of its attribute, which is empty for `getAttribute` and for
selectors; `element.nonce` has it, and so has a copy of the element.

### What the page and its server are told

Each thing that goes against a policy is a `securitypolicyviolation` event in a task of its own, at the element when that is in the page and
else at the document: files, redirects, frames, forms, the base, scripts, handlers and styles of the markup, `eval` and its kin, and what Trusted
Types want checked. `ContentGuard` finds them, and `WebPage.Violations.cs` tells of them. Handlers and `style` attributes are told of as they
come into the page, not when they are used.

- `blockedURI` is the address as the page named it, never the one that a redirect led to. An address that is not of the web is its scheme alone, and
  none has its user, password or fragment.
- Where a page in a frame goes by itself, the page around it is told the scheme alone, unless both are of one origin.
- `sample` has the first 40 characters of a text where the directive has `'report-sample'`, and always for Trusted Types.
- `sourceFile`, `lineNumber` and `columnNumber` say where the script stands that did it, by the address that the page named it by.

`report-uri` gets each as `application/csp-report`; `report-to`, which takes its place, as `application/reports+json` at the endpoint that the
`Reporting-Endpoints` header of the same answer names, over https alone. A report is a request of the page with the destination `Report`, under
the network's ordinary rules: local network, insecure parts of a secure page, and cookies of the page's own origin alone. It follows no redirect, is held to no policy, and counts
neither as a file of the page nor among its scripts' requests. It goes on when the page is gone. A server that has its page shown in a frame against its `frame-ancestors`
gets a report, and no page hears of that.

| Limit | |
|---|---|
| Told to a page | 4,096, and 4 Mi characters; of where pages in its frames go by themselves 64 more |
| Reports of a page | 100 different ones, each to at most 8 addresses and of at most 64 KiB |
| Reports of a window on their way (`PolicyReports`) | 8 at once for at most 30 seconds, 256 or 1 MiB that wait; the rest are left out |

### `upgrade-insecure-requests`

What the page names over `http:` is asked for over `https:`, but not on this computer: its files and frames, what its scripts ask, where its forms go, and
where its links and scripts lead to on its own host and port; redirects too. `PageIdentity.Resolve` changes the address of a file, `LoadGate.Upgraded` that of anything
else and `NetworkRequest.Upgraded` that of a redirect. The policies are asked about the new address, those that only report about the old one.
An answer that a host's own network brought from an address that was to be upgraded is not taken.
Every page in a frame has the same, whatever its origin. In a policy that only reports it does not count.

## Memory

`WebLimits.MemoryBudget` (1 GiB) holds for all that the page of the window and its frames keep together. It is one count for each document
of the window (`PageMemory`), which goes with that document: a page that is loaded while another is shown has its own. Each kind tells by how much
its own count has changed, where it counts anyway, and keeps its own limit as the most that it may take.

| Kind | What counts | Its own limit |
| --- | --- | --- |
| Images | decoded pixels, with those a decode reserves; the files kept for them that are not on the disk; the text of their sources; the markup of SVG | `ImageMemoryBudget` (512 MiB) for the pixels and again for the files, 256 Mi characters |
| Layouts | boxes, text, lines and the display lists, also those that are kept to find the element at a point, as `src/Darkraise/Layout/README.md` counts them | 256, 128 and 128 MiB a layout |
| Scripts | what was found when their heap was last measured, without the fonts | `ScriptLimits.MaxLiveBytes` (512 MiB), and as much for all frames, but see 4 |
| Fonts | the unpacked files, until no face has them; those in memory that wait to be unpacked | `FontMemoryBudget` (128 MiB) for the unpacked ones |
| Files that arrive | what is in memory of each until its body has ended, and for what is no image until the page's thread takes it | `MaxResourceBytes` (256 MiB) a file, `MaxFontBytes` for a font, 24 files at once in a document |
| Style sheets | their text and addresses | 32 Mi characters a document; one that does not fit is left out |

When it is full, they give way in this order, over all frames:

1. The kept files of images, those whose pixels are to be read yet last; then the pixels that the latest frame did not draw, the longest unused first.
2. An image or a font that still has no room is not taken: the image is laid out and drawn empty, the text is shown in the next font, once
   the files of fonts that no face uses any more are gone. An image whose address holds the file itself (`data:`, of more than 4 KiB) is not
   even read then: it has no size, and its `load` event comes. A shorter address is always taken. Scripts, layouts, fonts and style sheets
   that grow also take the pixels that are drawn.
3. A layout gets what scripts, fonts and style sheets leave, and at least a sixteenth of the whole for all layouts together: half of its room for boxes and text, a quarter for lines and a
   quarter for the display list, and past that it is cut as at its own limits. The window has at least half of what the frames and it share. Scripts that
   grow have a layout that holds more than that laid out again.
   The scripts, fonts and style sheets of all frames together have at most a quarter of the whole: past that the frame that
   grows has its scripts stopped, and its fonts and sheets are not taken, so that no frame takes what the window needs.
   A file that arrives for anything but an image takes the pixels too, and fails when it would not fit beside scripts, fonts and style
   sheets though all else gave way. An image that is not on the disk fails when it needs more than what is left, or when those that
   arrive in all frames would have more than a quarter of the whole. Images that still arrive in memory are ended, those of frames
   first and then the largest, when scripts, layouts, fonts, style sheets or such a file need their room; they count nothing for these.
4. Scripts are stopped when they, the fonts that are used and the style sheets need all of it on their own. Images never count against them.

What was left out comes back by itself, with the next `Update`, which `NextWake` asks for: an image once there is a
sixty-fourth of the whole more than it takes, a layout once there is so much more than when it was cut. Where something has to go again within
a minute of that, the next time waits for a second, and twice as long each time, up to 32 seconds, so nothing is read or laid out in turn with each frame.

What is left out is in the report, as at the kind's own limit, until it is there. What is let go of is given back when it goes: an image or a frame taken out of the document, a page that is closed; script objects with the
next measurement. The list of a printed document is its printer's and does not count.

### Files on the disk

An image or a font of a web server that grows past 1 MiB while it arrives goes on in a temporary file (`ArrivingFile`, `DiskFile`), from which an
image is decoded (in pieces of 16 KiB or more, `WindowedSource`), also again at another size, and a font is read when it is unpacked. Both happen in the background. A script, a
style sheet, a document and an SVG are whole in memory when they are read, and a smaller file is never on the disk.

- The files are in `WebPageOptions.TemporaryFolder`, or in the system's temporary folder. Their names are random and tell nothing of
  the page. On Windows nobody else can open one and the system deletes it with the last handle, also when the program breaks off;
  elsewhere only the user may read it, and it has no name from the start. Nothing opens, runs or marks them.
- A file is gone when the page lets go of it: an image's when it is dropped from the kept files or the page closes, a font's when it was
  unpacked.
- `WebLimits.DiskBudget` (1 GiB) holds for the page of the window and its frames together (`PageDisk`), and all frames have at most a quarter
  of it. They do not count as memory. When it is full, kept files go, those whose pixels are to be read yet last.
- A folder that takes no file, a full disk or a full budget leaves the file in memory, also one that is there in part. What cannot be
  read back is reported as an image or a font that could not be loaded.

## Code from text

The scripts of a page of the web may make code from text: `eval`, `new Function` and its kin, and `setTimeout` and `setInterval` with a
string, which run as a script of their own. A frame whose markup the page gives (`srcdoc`, `blob:`, `data:`) is as its page. A page
opened from a file, or given as markup, and the frames whose markup it gives never may: `eval` is undefined there, `Function` throws
a `TypeError`, and a timer's string is reported.

`CodePolicy` of the page's identity says whether a policy forbids it: each `Content-Security-Policy` header, and each `meta` element of the
head with one, from that element on: while a script after it loads, for the timers, events and `async` scripts too. Every policy has
to allow it.

| A policy with | Text |
|---|---|
| `script-src`, or without that `default-src`, that lacks `'unsafe-eval'` | becomes no code: Chrome's `EvalError`; a timer's string is dropped, and its number is 0. With `'trusted-types-eval'` a text that the page checked does where a policy has `require-trusted-types-for` |
| `require-trusted-types-for 'script'` | the same, whatever `script-src` says; the timers throw a `TypeError`. A `TrustedScript` that a policy of the page made is taken by `eval` and the timers where `'unsafe-eval'` is not missing |
| none of them, or only a `Content-Security-Policy-Report-Only` | becomes code; the page's `default` policy for texts is asked there too, and what goes against the policy is told |

`trustedTypes` makes policies as the `trusted-types` directives allow, and these make `TrustedHTML`, `TrustedScript` and
`TrustedScriptURL`. Under `require-trusted-types-for 'script'` the members and attributes that take markup, code or a script's address
(`innerHTML` and its kin, `document.write`, `srcdoc`, `DOMParser`, a script's `src` and text, `on…` attributes, the timers) take nothing
else: a plain text goes through the page's policy named `default`, and without one it is a `TypeError`. `eval` and `new Function` do not
ask that policy. The text of a script that another puts into the page is checked again there, unless it is
what such a member gave it. What a trusted text is for depends on what made it, not on its prototype.

The report names a refusal once for each page. A frame whose markup the page gives has the page's policies too, and a page that comes
from the cache has those that its answer was kept with. An error in such code has the file of the script that made it and the line and
column in the text; one of a script of another site is told as `Script error.` there too, and so is one in code that no script asked
for, as in Chrome: `setTimeout(eval, 0, text)`.

## Images

With a network, an `img` with `loading=lazy` is read once its box comes within 1,250 px of the viewport, and the load does not
wait for it. With a network, `srcset`, `sizes` and the `source` elements of a `picture` choose the file for the window's width and pixel
ratio (`ImageCandidates`), again when the window changes: the file before is shown until the new one's size is known. `sizes="auto"` on a lazy image
is the width it is laid out in when it comes near, and stays that when it is laid out in another one later, unlike in Chrome. Without one the `src` is
shown, because a page saved to disk has only that beside it.

`WebPage.Images` (a `WebImageStore`) holds the page's images. While the page loads, each `img` and `input type=image`
source is read once in the background for its header, which gives layout its natural size (width and height swapped
for EXIF orientations 5-8); the load completes when the sheets and the headers are read. Pixels are decoded only once
a display list draws the image, as background work, at most two at a time: converted to sRGB 8-bit BGRA with
premultiplied alpha (`DecodeToProfile`), turned upright, and downsized to the drawn size when that is at most half the
natural size (decoded again when the drawn size grows past the pixels held, or falls below half of them). Transforms
that magnify an image count: it is held at its drawn size times their scale, rounded up to a power of two so that an
animated scale decodes seldom, as long as `ImageMemoryBudget` has room for every image drawn. SVG is rasterized by the
same rule. Until its pixels arrive an image is drawn
empty, as Chrome draws it. `StateOf(item)` says where an `ImageItem` stands (`Loading`, `Shown`, `Broken`,
`NotShown`) and `FrameOf(item)` gives its current `WebImageFrame`, whose `Version` changes with its pixels; the pixels
belong to the page and are read on the owner thread before its next post. Animated GIF, WebP and PNG play on the
host's clock from the moment their frames arrive (a delay of 10 ms or less shows for 100 ms, as in Chrome);
`NextFrameAt` says when a drawn animation next changes, and `Update()` repaints when it has.

Limits (`WebLimits`, each reported): an image of more than `MaxImagePixels` (64 Mi pixels, 256 MiB of BGRA) is laid
out at its size and drawn empty; decoded pixels are held under `ImageMemoryBudget` (512 MiB) and `MemoryBudget` ("Memory"), each decode's full size
reserved before it starts, with images the latest display list did not draw evicted first, least recently drawn
first; an image that still does not fit is drawn empty until room is made; an animation whose frames pass
`MaxAnimationBytes` (256 MiB) shows its first frame. A page names at most 4,096 sources, or 256 Mi characters of them, at
a time: past that the sources no image in the document names are given back, and only then are new ones refused. An
inline `svg` is let go when it leaves the document. An empty `src` fails with an `error` event and no line in the report.

SVG files and inline `svg` elements are drawn by `WebPageOptions.SvgRasterizer`, by default the framework's own
(`SvgRasterizer.Default`; with null, SVG is laid out, drawn empty and reported). Before an SVG reaches it, the DOCTYPE (its entities included), processing instructions,
comments, `@import` in `style` elements and every `href`, `xlink:href` and `url()` that is neither a `#fragment` nor a
`data:` URI are removed and reported, as is what lies more than 256 elements deep; a `data:` URI holding SVG is
sanitized the same way, at most four documents deep. An inline `svg` is written as an SVG document at its content box's size, each element's computed `fill`,
`stroke`, `stroke-width`, `opacity` and `color`, and the `display` and `visibility` that hide it, written as
presentation attributes, with `fill-opacity`, `stroke-opacity`, `fill-rule`, `clip-rule`, the other `stroke-*` properties
(dashes in user units, along a `pathLength` too), `clip-path: url()` and a gradient's `stop-color` and `stop-opacity`, inherited
ones included (a colour's alpha is written as an opacity), the geometry properties and transforms its style sets as attributes too (so the page's style
sheets, `:hover` rules among them, reach the rasterizer; `transform-box: fill-box` on a `use` or inside one is reported, its box
not being known), SVG's mixed-case names restored, and `style`, `script` and `foreignObject` left out. An inline svg's
`text` and `tspan` are written as the outlines of their letters, which the text measurer gives (`TryWriteOutline`), so they are
drawn in the page's fonts and in their place among the shapes: with `x`, `y`, `dx` and `dy` lists, `text-anchor`,
`dominant-baseline`, `alignment-baseline`, letter and word spacing, `text-transform` and each part's own fill and stroke. Left
out are `textPath`, `rotate` and `textLength` (reported), `baseline-shift`, `text-decoration`, `paint-order` and right-to-left anchoring; a gradient's
box is that of each part, an emoji has one colour, and the letters are not hit or measured by `getBBox()`. The text of an SVG
file is drawn by a rasterizer whose `SupportedElements` have `text`, and else reported. A `use` element is written as a group holding a copy of what it
names by `#id` in any inline svg of the page or in an SVG file of the page's own origin (`SvgFiles`: read once, at most 64 files and
4 MiB, styled by the style sheets in it and not by the page's), a `symbol` or `svg` in the size it gives, styled by the rules of its own place
and by what the `use` element hands down (custom properties, fonts and `currentcolor` included); dashes along a `pathLength`
are not scaled in a copy from another svg, and a nested `svg` is always clipped to its size. Inside a `clipPath`, which holds no
groups, a `use` or `text` is written as the bare shapes. The markers of a `path`, `line`, `polyline` or `polygon` are written as
copies too, turned as Chrome turns them and cut off at their box, with `context-fill` and `context-stroke`; those of an SVG file
are not drawn. A `pattern` that fills a shape is written as copies of its tile cut out with the shape, 10,000 at most; a turned
or scaled one can show faint seams between its tiles, and one on a stroke, on text or on a shape a `use` element shows is
reported. A `mask` of plain opaque white shapes is written as a clip path of them, without the mask's own box; any other is
reported and hides nothing, as are a `filter`, a `mix-blend-mode` and a `mask-image` picture on an element inside the svg.
The copies of all a page's svgs together end at 100,000 elements. A gradient or `clipPath` of another inline svg that is displayed is written along.
The `svg` is drawn again when its serialization changes. Its shapes are the pointer's targets, hovered, listened
to and focused as other elements are (`SvgDrawing`, in the layout module's README).

`background-image: url()` draws local files and `data:` addresses through the same store and limits: an `ImageItem` whose
`IsBackground` is set, with the area it paints (`Clip`, `ClipRadii`), its first image (`Destination`, measured on the device
pixels its box covers) and how it repeats from there. An address is relative to the style sheet that writes it. The file is
read once a box that shows it is painted, so its image comes after the page has loaded; one that cannot be read is reported
and shows nothing.
A `background-attachment: fixed` layer is placed in the viewport, except inside a transform.

## Fonts of the page

`PageFonts` holds the faces of one document: those of its `@font-face` rules, those that scripts add to `document.fonts`, and
the files behind them. `PageFontMeasurer` stands around the host's `ITextMeasurer` and measures text in them; all other text
goes to the host. Only the framework's own reader sees a file (`PageFontFile`: TrueType, OpenType, WOFF and WOFF2, by what the
file says it is). `WebPageOptions.LoadsFonts` turns all of it off.

- Which face a text gets is the standard's matching (CSS Fonts 4, `FontMatching`) over the faces of a family by stretch, style
  and weight, those with a `unicode-range` put together to one. A character that a face lacks goes on through the family
  list, then to the host's fonts. A face that is not bold or slanted enough is made so, as in Chrome.
- Letters are kerned across inline elements that nothing stands between, as Chrome does, which shapes their text as one. A
  space or a non-breaking hyphen that a font lacks is made from the one that it has.
- A file is asked for when laid out text needs a character of its face, when a box's lines are as high as the face, or when a
  length in `ex` or `ch` is a part of it, and then once for the whole document. The sources are
  tried in order; `local()` is a font of the system by its full name, where the host's measurer can tell
  (`ITextMeasurer.ResolveInstalled`).
- Requests are made with CORS and no credentials for other origins, and the page's rules for addresses and mixed content
  hold. Without a network only local files beside the page and `data:` addresses are read, as with images.
- Text waits by `font-display` as in Chrome: invisible for 3 s (`auto`, `block`) or 100 ms (`fallback`, `optional`), or in the
  next font at once (`swap`); after 3 s more `fallback`, and `optional` at once, keep what they show. Then only the boxes whose text may use the face
  are laid out again.
- `WebLimits.MaxFontBytes` holds one file, which may be three times as large unpacked, and `FontMemoryBudget` all of a page's
  together (a frame has a sixteenth); a page has at most 4,096 faces and 1,024 files. Reading a file off the page's thread may
  take 5 s and all of them 20 s. A file past a limit or that cannot be read is reported, and the next source is tried.
- The glyph outlines that are kept hold four million points for all fonts of a page together. An outline may take 250 ms, and
  those that take more than 5 ms may take 2 s together; the next slow one ends its font (`PageFonts.OutlineOf`). A style uses
  the first 256 families of its list and the last 256 of its `font-feature-settings` and `font-variation-settings`.
- A frame has the faces of its own document. Text in a shadow tree uses the document's, and an `@font-face` in the tree's own
  sheets is none, both as in Chrome.
- How a painter draws the text: "Text in a font of the page" in the layout module's README.

## Interaction

The host dispatches input in CSS pixels from the viewport's top left (it divides its own coordinates by the zoom):
`DispatchPointer` (down, move, up, leave, the wheel, and cancel for a press the system took away), `DispatchKey` and
`DispatchKeyUp` (DOM `key` names) and `DispatchTextInput`. The host gives the page every key before it acts on one itself, a
letter and a lone modifier included, with the physical key's `Code`, its `KeyCode` and whether it repeats. `DispatchKey`
returns true for a key the page used or a script refused: the host does nothing with it then, and drops the character it
would type. A character key in a text field gives false, because its text comes through `DispatchTextInput`. The page keeps
hover, `:active`, focus and `:focus-visible`, `:target`, the text selection and each
form field's state, and asks for a new frame through `Update`. What stands under a still pointer after a scroll or a new
layout is hovered with that frame, a button down or not; until then what held content that a script replaced stays hovered.
The control of a hovered or pressed label is hovered or `:active` with it.

- **Zoom and viewport.** `SetViewport(width, height, deviceScale)` takes the view in device-independent pixels;
  `Zoom` (0.25 to 5, `WebZoom.Step` walks the browser levels) divides it into the CSS viewport, so media queries
  follow, and `SetZoom(zoom, x, y)` keeps the document under a point. A change re-reads linked sheets whose `media`
  matches only now. The zoom times the device scale is `devicePixelRatio` and the `resolution` of media queries; borders,
  outlines and text decorations are whole device pixels thick at it, background images and gradients are measured on the device
  pixels their box covers at it, and images are decoded for their drawn size times it and the scale
  of the transforms around them. `ColorScheme`
  drives `prefers-color-scheme`, and `PrefersReducedMotion` `prefers-reduced-motion`.
- **Selection.** Drag, double click (a word), triple click (a paragraph), Shift+click and Ctrl+A select DOM text. A point's
  place in the text is looked for from the element the hit test gives, through its transforms: on its own text, or else on
  the nearest line of its block, column or cell. Beside a line that is its nearer end, above the first line its start and
  below the last one its end (`TextPlaces`). On an image, the half towards which the text runs where it stands is behind it.
  Shift+click, and a drag with the last press held, extend by words after a double
  click and by paragraphs after a triple click. A word goes on through inline elements, and a run of Chinese, Japanese or Korean
  letters is one; a paragraph ends at a block, a `br` or a preserved line break, and at its end a double click takes nothing,
  unless the page's text ends there. An element with `user-select: all` is taken whole by one click; `user-select: none` is
  skipped. A press on such text, on a button, an image, a video or a control without text leaves the selection as it is, and so
  does one on a link until it becomes a drag, which selects the link's text. A click that leaves text selected in a label does
  nothing to its control. A text field that takes the focus takes the selection, and a press on a disabled one ends it (its text
  cannot be selected here). The two ends move with a script's changes as those of a DOM range do: a restyle and a new layout
  keep them, an end in a text that is replaced goes to its start, and one in a removed node to where that stood.
  `SelectedText` is plain text with
  rendered white space and a line break between blocks, its letters as written rather than as `text-transform` shows them. The
  display list draws a highlight under selected text in
  the `::selection` background or `SelectionColor` (a host sets it again after a theme switch), and the text in the `::selection` colour.
- **Highlights.** What a script registers in `CSS.highlights` (`Highlight` over `Range` and `StaticRange`) is drawn under the
  matches of a search and the selection, in the order of the priorities and then of the `set` calls. `::highlight(name)` rules give it `color`
  (or `-webkit-text-fill-color`), `background-color`, `text-decoration` and `text-shadow`; the other properties do
  nothing, and neither do a stroke and emphasis marks. What a rule leaves out comes from the same highlight of the element around.
  `getComputedStyle(element, "::highlight(name)")` tells of the element's own rules alone, and a highlight's `type` changes nothing.
  One frame has room for 250,000 ranges, as many styles, and as many parts, lines and shadows; text has those of 64 highlights at most.
- **ImageData** holds pixels for a script, without a canvas that could draw them; it cannot be cloned.
- **Links.** A `#fragment` link (or `ScrollToFragment`) opens the closed `details` and `hidden=until-found` around its target (after a `beforematch` event; finding text in the page opens
  neither) and scrolls the target's top, less `scroll-margin-top` and clear of the view's `scroll-padding-top`, to the
  top of each scroll container around it and of the viewport, and sets `:target`. The target takes the focus when it can,
  and otherwise the focused element loses it; a fragment that names nothing ends the `:target`. A `javascript:` link runs its code
  in the page after the click's listeners and never reaches the host (one that a script follows runs as a task of its
  own in a later `Update`, so a link that clicks itself leaves the page its time); any other link raises
  `NavigationRequested` with the resolved location and whether a new window was asked for (Ctrl+click, Ctrl+Enter or a middle click); an empty
  address is the page's own.
- **Forms** (`WebPage.Submissions.cs`). Without a `Network` submitting a form is reported, not done, unless a script takes its
  `submit` event. With one the page raises `NavigationRequested`, whose `Navigation` has the address, the method, the body and
  its type; the page sends nothing itself. `method=dialog` closes the dialog around the form in both cases.
  - A button (an image button too), Enter in a field and `requestSubmit()` check the controls and fire `submit`; `form.submit()`
    does neither. All fire `formdata`, whose listeners may change what is sent. What a script submits leaves once the script has
    ended, and the last place it named counts; only for a new window does it need a click or key press of the user, which it uses
    up. The action starts from the page's base address.
  - The entries (`FormSubmissionEntries`, which `new FormData(form)` shares) are Chrome's: the submitting button, an image
    button's `x` and `y`, `dirname`, `_charset_`, controls tied by `form=`, line breaks as CR LF and those of `wrap=hard`.
    `<input type=file>` cannot be given a file: it sends an empty one, as in a browser where none was chosen.
  - `FormSubmission.Create` makes the address and body from the form, the button's `form...` attributes, the entries and the page's
    address and encoding alone. GET puts the entries in place of the action's query. POST writes
    `application/x-www-form-urlencoded`, `multipart/form-data` or `text/plain`, byte for byte as Chrome does, in the first
    encoding that `accept-charset` names or the document's; a character it lacks is sent as `&#1234;`.
  - A `target` other than the page's own window, or Ctrl with the click, asks for a new window. A `javascript:` action runs in the page.
    A `mailto:` address takes the entries as its query or `body=`; it and any other scheme come without a `Navigation`. A local
    file is opened without what the form sends, and never from a web page.
  - A body is held to `WebLimits.MaxResourceBytes` and an address to 2 MiB; a larger form is not sent and reported.
- **Validation** (`FieldValidity`). `required`, `type=email` and `url`, `pattern`, `min`, `max`, `step`, `minlength`, `maxlength`
  and `setCustomValidity` are checked as in Chrome and told by `validity`, `validationMessage` (Chrome's English words), `:invalid`
  and the other pseudo-classes, which are styled again only where a field came to match others of them. A form that is not valid
  is not submitted (unless `novalidate` or `formnovalidate`): `invalid` fires at each control and the first one gets the focus. The
  message itself is not drawn. A pattern of more than 2,048 characters, one that takes over 100 ms, or
  one with the sets of the `v` flag (`[[a-z]--[aeiou]]`), lets everything through.
- **Fields.** `FieldOf(element)` gives a `FormFieldState` made from the markup; clicks, Space and the arrow keys
  toggle checkboxes, move radio groups, step ranges (a range's thumb also follows a drag) and choose options.
  Home, End, Page Up, Page Down and the first letters of a label choose in a focused select, shut or not;
  `FormFieldItem.RangeThumb` is where the page takes a range's thumb to be, for the painter to draw it there;
  `SetFieldValue`, `SetFieldSelection`, `SetSelectedIndex` and `DispatchTextInput` edit as the user does, firing
  `input` at each edit and `change` with it, but for a text field only when it loses focus or Enter commits it. The display list paints each
  field's value, placeholder (in the font, colour, opacity, spacing, alignment and decorations of `::placeholder`) or chosen option. What the user enters is cut at `maxlength`, and a number
  field takes the characters of numbers only and steps on the up and down arrows; a script's value is held to neither. A
  text area has one scroll offset, which the wheel, the caret, `scrollTop` and the field editor move; it keeps its size, and
  `resize` shows no grip. Radio buttons are one group by name and form owner (`RadioGroups`), and one that comes checked, by a script or in the markup, unchecks the others.
- **Scrolling.** The wheel scrolls the innermost scroll container under the pointer that can move, then the page. The
  arrows, Space, Page Up, Page Down, Home and End do the same from the focused element, or else from what was pressed
  last. A page whose own `overflow` is `hidden` is scrolled by scripts and by the focus alone. When nothing moves,
  `DispatchKey` and `DispatchPointer` return false.
- **Smooth scrolling.** `behavior: 'smooth'` and `scroll-behavior: smooth` move the page and scroll containers a step at each
  `Update` (`NextWake` asks for them) for as long as Chrome does, on a curve near its own, so scroll events, observers and
  animation frames see what is painted. A scroll by the user ends it where it is, and `PrefersReducedMotion` makes it one jump.
  The scroll methods return `undefined`, where Chrome 150 returns a promise, and there is no `scrollend`.
- **Find in page.** `Find(text, matchCase)` highlights every match in what the page shows and scrolls to the first in or below
  the view, `FindNext` goes to the next or previous one round the ends, `Found` tells how many there are and which is current,
  and `StopFinding` ends it. A match goes over inline elements and line ends, with white space and capitals as they are
  shown, and not from one block into the next or over a `br`. The text is looked for again in each new layout. At most 10,000
  matches count, of a text of 256 characters, within `LayoutTimeout`; `IsComplete` tells of what was left out. Accents count
  (`cafe` does not find `café`, as it does in Chrome), and what a form field holds is not searched.
- **Focus.** Tab and Shift+Tab follow the sequential focus order (positive `tabindex` first, one stop per radio group);
  `DispatchKey` returns false when the focus leaves the page. With nothing focused they go on from what was pressed last,
  from the fragment's target, or from where the element that had the focus is or stood. An element that takes the focus is
  scrolled into view in every scroll container around it: to the middle when it was out of view, to the nearer edge when it
  was partly in view. Tab selects the text of a single-line field and goes back to a text area's caret, which a click places.
  An element that is disabled, hidden or made inert loses the focus before the next key and with the
  next frame. The first `autofocus` element that can take the focus has it once the page is laid out, one a script inserts
  too, unless the page starts at a fragment, another element has the focus, or one had it by `autofocus` before. An `inert` part of the page is passed through by the pointer and over by
  the focus. Of the `details` of one `name`, opening one closes the others, and one that comes open, or takes the name,
  where another is open is closed.
- **Keys from right to left.** Without a field editor of the host, the left key goes back by a character in the order of the text
  and the right key forward, also in a field from right to left, where Chrome goes the way of the arrow. In a range from right to
  left the left key makes the value smaller, where Chrome makes it larger. Pointers follow what is shown.
- **Vertical text.** With a measurer that cannot set upright letters, as that of the Win32UI `WebView`, a page with `writing-mode` is
  laid out horizontally and says so once (`LayoutIssueKind.WritingMode`). Elsewhere the pointer, selection and search follow its lines.
- **Dialogs.** `showModal()` draws the dialog over the page on its `::backdrop`, centred in the viewport (`:modal`), moves
  the focus to its `autofocus` element, its first focusable one or itself, and keeps the rest of the page from the pointer
  and the focus until it closes and gives the focus back. Escape fires `cancel` and closes the dialog on top; a page can
  refuse that once until the user acts on it again.
- **Field editor.** With `WebPageOptions.FieldEditor`, the page asks the host to lay an editor over the focused text
  field once it is painted and on top (`OpenEditor` with its content box, that of a single line without its `text-indent`,
  and with its font, colours, `text-align`, `letter-spacing` and `text-transform`), and to remove it when the field loses
  focus. `OpenEditor` comes again for the same field when a scroll, a layout or a zoom moved it, with the same update as the
  frame that shows it there, or a script changed its value, selection or scroll offset (`ScrollY`). While the field's border
  box is not wholly inside the viewport and every clip around it, or something lies over the middle or a corner of its
  content box, `IsHidden` is set (a corner that a radius rounds off is not looked at): the page draws the field, and the
  editor shows nothing and keeps the keyboard, its caret and its undo. A cover that touches only an edge between corners
  is not seen. A field that cannot be wholly in view, as one longer than the viewport, has its editor where the user
  went to it or edited it, until it moves. A key that edits, an edit the editor reports or `ShowEditedField` (an input
  method's first key) brings a hidden field into view; what an undo takes back does not, as in Chrome. PageUp and
  PageDown scroll the page from a single line. A field that a transform scales or turns gets no editor: the page draws
  and edits it itself. The editor tells the page how far it scrolled a text area's text itself (`SetFieldScroll`). It
  gives each key to `DispatchKey` before it acts on it: the page keeps Tab, Escape and a single line's Enter, and leaves
  the rest to it. So with a press, through `DispatchPointer`: the editor places its caret and selects only when
  `PressedField` is its field afterwards, which is null for a press a script cancelled. It reports an edit with its
  caret (`SetFieldValue`). `OpenOptions` asks the host to show a select's options, on a click, Enter, Space or Alt with
  an arrow that no script refused.

## Scripts

With `WebPageOptions.RunsScripts` false no script or handler attribute runs, and each script is reported. Otherwise the
document's classic scripts run once its load completes, after its sheets, image headers and local script files
(`<script src>`, read in the background with the sheets) are read: in document order, then the `defer` and `async`
ones, each followed by its microtask checkpoint, in one `Darkraise.Scripting` engine per document held to
`WebLimits.Scripts`. The whole document is parsed first, so a script sees elements after it, where a browser would not
yet. A script that a script makes with `createElement` runs once it is in the document with a text or a `src`: an inline
one before the call that put it there returns, a local file once it is read, one after the other in the order they were
put in (of the web, each `async` one as soon as it is read), with its `load` or `error` event. One that `innerHTML` writes never runs, as in Chrome.
A page of the web runs its scripts while its files arrive (§A page appears early); what follows here holds for both.
`nomodule` scripts are left out, as in Chrome.
Network scripts of a page without a network do not run and are reported. The DOM is in
`Bindings/`: an interface object and prototype for each node kind (`Node`, `Element`, `HTMLElement`, `Text`, `Comment`,
`Document`, `DocumentFragment`, `NodeList`, `HTMLCollection`, `Window`, `MediaQueryList`), `EventTarget`, which a
script can construct and extend, a wrapper made the first time a script reaches a node and kept on it, and Chrome's
exceptions (`DOMException`, its names and messages). The window,
document and node-tree members of the plan's DOM surface are there: lookups, selector queries, element and text
creation, navigation, insertion and removal, `insertAdjacentElement`, `textContent`, clones, live `childNodes`,
`children` and `getElementsBy*`, static `querySelectorAll`, `document.forms`, the viewport, `scrollingElement`,
scrolling, `matchMedia`, `screen` (the view, for a page learns nothing of the real one), `performance` with the times of the page's load, marks and measures, `location`, `history`, timers, animation and idle callbacks, `queueMicrotask`, `btoa` and `atob`. An element is a member of the window by its `id` too (an image or a form
also by its `name`), behind the window's own members and the scripts' variables (`WindowNames`). The members of old HTML
(`document.body.bgColor`, `table.cellPadding`, `font.size`) give the text of their attribute (`DomBindings.OldAttributes.cs`), and in
quirks mode class names and ids are found whatever the case of their letters, but for `getElementById`.

**Modules** (`WebPage.Modules.cs`, the `IModuleHost` of the engine, which links and runs them; [its
README](../Scripting/README.md#modules)):

- A module's file is asked for in the mode `Cors`, without the cookies of other origins unless the element has
  `crossorigin=use-credentials`. What it imports is asked for as it was, with the importing file as the referrer. The server has
  to say that it is JavaScript, or JSON for `with { type: 'json' }`, and `integrity` holds for the file that the element names.
  `PageFiles` keeps these answers apart from those of classic scripts.
- `data:` addresses and the page's own `blob:` ones are modules too. A page opened from a file loads no module file of this
  computer, as in Chrome: it runs the modules written in it, which import from the web when the page has a network.
- A module script takes its place among the classic scripts, where the parser would meet it: from there what it imports is loaded.
  It runs with the deferred scripts in order or, with `async` or put in by a script, as soon as all of it is there. The files that the markup names itself
  are asked for before that, while the page waits for its sheets, and a `modulepreload` link's too, which hears `load` or `error`.
- `import()` in a script starts from the file it stands in, in a handler from the document. In a script of another origin, whose errors the page is not
  told either, only whole addresses and names of an import map work (HTML's rule).
- **Import maps** (`ImportMaps.cs`): `imports` and `scopes` of every inline `type=importmap` script, joined in order. A later map
  changes no name that was imported before. `integrity` in a map says what hash a module has whose element says nothing; the first map to name an address counts. A map in a file is not read. Rules that are left out are reported.
- A file that is missing is reported with its address, the reason and the file that imports it. The element of each script that needs it
  hears `error`, and the scripts behind it run. Any other error is the window's, at its place in the module's file.
- Limits: 10,000 modules, `ScriptLimits.MaxLiveBytes / 4` characters of all together (128 Mi), 1 Mi characters of import maps, and 50,000 names
  imported before a later map. A text of 16 Ki characters or more is read into code as background work,
  that of a classic script too; the code that waits for its turn counts for the scripts' memory, up to an eighth of it, and the rest is read at its turn.

**Other documents** (`DomBindings.InertDocuments.cs`) come from `DOMParser`, `document.implementation` and an
`XMLHttpRequest`. Such an `HtmlDocument` has an `InertDocument`: nothing in it is loaded or runs, and no handler of its
attributes is called, until its nodes are put into the page; a script that a parser made never runs. Code that asks whether an
element is on the page asks `DomBindings.IsInPage`, not whether its root is a document. XML (`XmlDocumentReader`) is read
without a document type definition, 5,000 elements deep at most, and what is not well-formed gives a `parsererror` element, as in
Chrome; processing instructions and the document type are left out. `XMLSerializer` and the `innerHTML` of an XML document
write XML (`XmlMarkup`). Addresses in such a document are resolved against the page's, and setting `innerHTML` in an XML
document parses HTML. A `noscript` that was read there, or in the content of a template, has markup in it, so its text is written
escaped, as the text of a `style` or a `script` of a drawing is: written and read again, markup has no element that it had not
before. A click or a form there leads nowhere. What the page's `template` elements hold belongs to such a document too
(`HtmlDocument.ContentsDocument`), so markup a script puts into a template loads and runs nothing before it is on the page.

**`document.write`** (`DomBindings.Writing.cs`): the parser has read the whole document before its first script runs, so what a
classic script of the markup writes is put in behind that script: at once when every element it began has ended (`WrittenMarkup`), so
the script finds what it wrote, and the rest once it ends. The scripts among it run after it and before the document's next one. What is written later or by an `async`, deferred or module script is left out and reported;
`open` and `close` do nothing. The document of a blank frame that the page made (Frames) is written anew instead: `open` empties it, what is written is put in when its elements have ended or the
script has, its scripts run in order, each file before what follows it, and after `close` the window and the frame's element hear `load`.

Elements have their attributes, `classList`, `dataset`, `innerHTML`, `outerHTML` and `insertAdjacentHTML` (written by
`DomMarkup`, the standard's serialization), `style` and `getComputedStyle`, geometry and scrolling, `focus`, `blur`,
`click`, and the members of their own interface: form fields, `select` and `option`, `form`, `img` and `Image`,
`link`, `style`, `script`, `template`, `details`, `dialog`, `progress`, `meter`, `output`, `ol`, `li`, tables with
their rows and cells, and a link's address by its parts (`WebAddress`, read, escaped
and set as the URL standard has it). A field's value and checkedness are `FormFieldState`'s, the
ones the user sees; a script that sets them fires no event. An image loads from the moment a script makes it or sets
its `src`, and its `load` or `error` event is dropped when it names another source, or none, before the event is due.
A `link` that a script adds or changes has its sheet read, while the sheet before it stays, and then its `load` or
`error` event; a sheet whose `media` does not match is not read until it does, and counts as loaded. A `rel=preload`
link has the file it names read for those events alone, and shows a style sheet once a script turns it into one.
Reading geometry lays the page out when it changed. `style` holds the declarations of the `style` attribute as
longhands, by index and under their CSS and camel case names; it writes them as Chrome does, values normalized and
shorthands put together again where their longhands allow. A property or value outside the subset is reported. A set
property that a later one of the other form, logical or physical, would hide moves to the end, as in Chrome; unlike there,
longhands with such a one between them are not put together, for the text would say something else. A colour is written as `rgb()` or `rgba()` also where Chrome keeps `lab()`,
`oklch()` or `color-mix()`. `getComputedStyle` lays the page out first for an element in a container that rules ask for the size of, gives shorthands too, and the used value of
`width`, `height`, `margin`, `padding`, a positioned box's insets, a grid's tracks, `transform` (a matrix) and
`transform-origin` where the element has a box; an automatic `min-width` or `min-height` is `0px` but on a flex or grid
item. An element of an inline `svg` keeps
SVG's spelling (`linearGradient`, `viewBox`) in `tagName`, attribute names and markup. `createElementNS` makes elements
of the HTML and SVG namespaces, so a script can build an `svg` node by node, and it is drawn again after each change; an
element of any other namespace is in the tree and is not shown. An SVG name's prefix is dropped. The attribute members
with a namespace (`setAttributeNS`) know none, XLink, XML and XMLNS, as the prefix the attribute is kept with.
A shape or a group has `getBoundingClientRect` and `getBBox`, both without its stroke. `checkVisibility` answers by an
element's styles, closed `details` and `content-visibility: hidden` around it. A page that came with `http`, but for one of this computer, is no secure context: `isSecureContext` is false,
and `navigator.clipboard` and `crypto.randomUUID` are undefined. A file has no cookies and no referrer, and `document.hasFocus()` is always true.

An attribute is an `Attr` for a script that asks for one (`attributes`, `getAttributeNode`), made then (`DomBindings.Attributes.cs`);
the parser's own keeps no wrapper. `TreeWalker` and `NodeIterator` (`DomBindings.Traversal.cs`) follow the standard, also when a node is
taken out while it is walked past, as sanitizers do. `document.evaluate` and `XPathEvaluator` run .NET's XPath 1.0 over a navigator of
the document (`DomXPath.cs`), whose every step counts as one of the script's; names are compared as HTML writes them, in lower case.
The functions over texts (`contains`, `translate`, `normalize-space` and the like) are our own (`XPathTexts.cs`), because .NET's work on a
text of any length without a step.

Members for fields and lists:

- A form's controls are found by index, `id` and `name` in `form.elements` and on the form itself, where a name hides the
  form's own member as in browsers, and where a control asked for by a name is still found once it is renamed; several of one name are a `RadioNodeList`. Any `HTMLCollection` takes an `id` or `name`.
- A select has `options` (an assigned index, `length`, `add` and `remove` change it), `selectedOptions` and the `Option`
  constructor; one with `multiple` holds any number of chosen options, and each is painted. Each option keeps its own
  selectedness and whether a script or the user chose it (`OptionState`), wherever it is moved; the select's state
  (`FormFieldState`) follows the standard's steps as options come, go and are marked, and shows its first enabled option
  when a drop-down is left without one.
- `value` is sanitized by the input's type (HTML §4.10.5.1) when it is read from the markup, set by a script or the type
  changes; `valueAsNumber` reads and writes the date and time types too (`DateFieldValue`), and `stepUp`
  and `stepDown` step them, numbers and ranges without an event. `select()` focuses the field.
- A live list is collected again only after a change it can see (`DomBindings.Lookup.cs`: nodes, elements, names, the
  classes asked for), so a loop that writes styles or text to its elements costs a step each; ids have an index.

Custom elements, shadow trees and sheets:

- `customElements` defines elements of their own name and, with `is`, built-in ones (`DomBindings.CustomElements.cs`). What
  happens to such an element waits in a queue, which the call that caused it empties before it returns, else a microtask.
  A constructor that throws leaves an undefined element. `attachInternals` gives the shadow root, states and the form's
  part: value, validity, labels; `formDisabledCallback` also tells of a fieldset around it. A definition takes over its own
  elements alone, for others may wait in the queue of the call around it.
- `attachShadow` and, in a document's own markup or `setHTMLUnsafe`, `<template shadowrootmode>` give an element a shadow
  tree (`HtmlShadowRoot`), whose slots show the host's children (`DomBindings.Shadow.cs`). `FlatTree` is the tree as it is
  styled, laid out, hit, focused and selected; `IsInPage` counts shadow trees, `IsInDocument` does not. `slotchange` is told of the
  slots that show others than before, a second slot of a name among them when the first goes. An event goes
  through slots and hosts, and each listener sees the target its own tree knows. Nothing tells a closed tree: not
  `shadowRoot`, `composedPath`, `elementFromPoint`, `activeElement`, `getHTML`, nor the text and the ends of the selection.
- `sheet`, `document.styleSheets`, the `CSSStyleSheet` constructor and `adoptedStyleSheets` give the cascade's own rules
  (`DomBindings.Sheets.cs`). A rule is never changed: another one takes its place, up to the sheet. `insertRule` behind the
  last rule adds that one to the cascade; every other change builds the rules of its tree again. Either way only the elements
  that a changed rule matches are styled again. A sheet of another
  origin that was not asked for with CORS keeps its rules to itself (`SecurityError`). An imported sheet has no object.

Left out, so undefined for a script, which can only test for them (a call or `new` throws):

- of the window: `Path2D`, `DOMMatrix`, `AudioContext`,
  `speechSynthesis`, `SharedWorker`, `navigator.serviceWorker` (as in a browser that keeps no storage),
  `visualViewport`, `close`, and without a network `WebSocket`, `EventSource`, `Worker`, `fetch`,
  `Request`, `Response`, `Headers`, `XMLHttpRequest` and `navigator.sendBeacon`;
- of the document: `caretPositionFromPoint`, `startViewTransition`, `designMode`;
- of elements: `requestFullscreen`, `setRangeText`, `valueAsDate`, `srcset` and `sizes` without a network;
- of the selection: `modify`, `containsNode` and `deleteFromDocument`;
- of an SVG element the objects of its geometry (`createSVGPoint`, `getTotalLength`, `width.baseVal`); its `className` is a text.
  `HTMLUnknownElement` is left out.

`indexedDB` (`DomBindings.IndexedDb.cs`, `DomIndexedDb.cs`, `IndexedRecords.cs`) keeps its databases in memory for as long as
the page is there, as a browser does for a profile that it forgets. Each document has its own: a frame does not see those of
its page. One request is one task, of which some run in one turn, and the transactions run one after another, also those that could run beside each other.
What is stored is a copy and counts on the page's heap. An error that a listener throws ends its transaction. More than
2^20 characters of names of databases that wait are left out.

`innerText` and `outerText` give the text as it is shown (`RenderedText.cs`, HTML §3.2.7): by the computed styles, without the
boxes, so `text-transform`, white space, hidden parts and the breaks around blocks, lines and cells count.

`element.animate`, `Animation`, `KeyframeEffect` and `document.timeline` (`DomBindings.Animations.cs`, `DomAnimation.cs`) keep
their times, promises and events on the page's clock, and the style engine shows what they set as it does the animations of
sheets. Where a page shows no motion a finite one shows its end at once, and its `finish` still comes in its time. An
effect or a frame with the composite `add` or `accumulate` goes on top of the value below it
(`ValueInterpolation.Addition.cs`); transforms to accumulate that are of other functions are joined as with `add`, and a list
of more than 1,024 parts starts anew. `iterationComposite` is not there. `getAnimations` gives the
animations of scripts alone, not those that CSS started.

There, and saying no, so that a script goes on as it does where they fail:

- `WebSocket`, `EventSource` and `Worker` (`DomBindings.Connections.cs`) check their arguments as Chrome does, and each then
  fails in a task of its own with the events of one whose server is not there (`error`, and for a socket `close` with 1006),
  with a line in the report; nothing goes to the network.
- `Notification.permission` is always `denied`, and a notification gets an `error` event.
- `crypto.subtle` of a secure page has `digest` (SHA-1, 256, 384 and 512); what needs a key is a `NotSupportedError`.
- A video and an audio know no format (`canPlayType` gives `""`, `play()` a `NotSupportedError`), `getContext` of a canvas
  gives null and its `toDataURL()` the empty `data:,`, and `files` of a file field is an empty `FileList`.
- `document.fonts` holds the faces of the document's `@font-face` rules and the `FontFace` objects a script adds, with `load()`,
  `check()`, `ready`, `status` and the `loading` events (`DomBindings.Fonts.cs`). A `FontFace` takes sources or a buffer; one
  of at most 1 MiB is read at once.
- `navigator.userAgent` is what the requests say (`PageNetworkOptions.UserAgent`), in frames too, and `appVersion` the same without
  `Mozilla/`; `navigator` has no plugins, shows no PDF files and tells four processors for every machine; the document is never full screen
  and supports no editing command but `copy` (`DomBindings.Reflected.cs`, which has the properties that only hold an attribute too).
- An image's `decode()` settles once its header was read, or failed: the pixels come when it is drawn.

`BroadcastChannel` reaches the other channels of its name in this page and in the frames of its window that are of its
origin, not in other windows. `PerformanceObserver` tells of marks, measures and the page's load, which is what
`supportedEntryTypes` says. The scripts that `createContextualFragment` parses run once they are
put into the page, which those of `innerHTML` never do.

`history` is the page's (Navigation, History) and, without a network, shows a script the entries of its document alone:
`pushState` and `replaceState` give the address another
fragment or, as Chrome does for a file, another query (`location.search`); another path is a `SecurityError`, and calls
past 200 in ten seconds do nothing. A fragment of the page makes an entry too, except through `location.replace` and
what a script sets `location` to before the page has loaded. `back`, `forward` and `go` show an entry
in a task of its own: `popstate`, where it was scrolled to unless `scrollRestoration` is `manual`, `hashchange`. An
entry of another document asks the host for it. Going past either end does nothing, and `go(0)` asks the host for a reload.

`MessageChannel` makes two `MessagePort`s (`DomBindings.Messages.cs`): what is posted to one comes to the other as a copy, each message in a
task of its own, once that has an `onmessage` or was started. A port that is named to go along with a message belongs to the window that gets
it, with the messages that wait for it. Of an `ArrayBuffer` named so a copy goes, and the sender keeps its own; no other object can be named.
What waits counts to the page's heap, with what waits in the ports that a message has with it; from another page at most 1,000 messages or 64 MiB wait at a port.
Ports lie at most 16 deep in the messages of other ports, and never in themselves: such a message is left out. A message that arrives
nowhere closes the ports it had, so that their other ends keep nothing of it.

`URL` and `URLSearchParams` read addresses as links do (`WebAddress`). `AbortSignal` has
`abort`, `any` and `timeout`, and a listener takes a `signal`.

`Blob` and `File` are made from strings and other blobs; a slice, and a file made of one blob, share its bytes, which count
against the live heap once. `FileReader` reads one as text (UTF-8, UTF-16 and windows-1252), a `data:` address or a binary
string, and tells of it in tasks. `structuredClone` refuses a blob, which Chrome copies. `URL.createObjectURL` gives
a `blob:null/…` address, at most 1,024 at a time (`QuotaExceededError` past it), until it is revoked, or the document goes: the
`src` of an image, a `url()`, or the `href` of a link that saves it. An image keeps the bytes it was given, so one that
shows, or that a script holds, outlives the revocation; another image given the address meanwhile may show it too, where
Chrome fails it. `FormData` is filled by hand or from a form, with what the form would send and the `formdata` event.

A click on a link with `download` whose address is `blob:` or `data:` saves its file through `IWebHost.SaveFile`, whose
default refuses. It takes user activation and uses it up, and one press of a button or a key saves at most one file, however
often scripts click, those at addresses of the page's own site and files that the page only navigates to (Navigation) among them; the user's own click on the link counts however long its listeners kept a message open. The bytes are taken at the click; the host is called in a post of its own once the script and the
input have ended, so its dialog may run a message loop, and one file is asked about at a time. The name is the page's, made
safe (`DownloadName`: no separators, drives, control or text direction characters, device names, `desktop.ini` and its like, Windows shortcut
extensions, at most 120 characters), and `IsOfUser` says whether the user clicked the link itself. The host asks the user, at the
least where that is false, and no script learns where the file went or whether it
was saved. A link with `download` to an address of another site asks the host to navigate, as without it, and a `blob:` link without
`download` is not opened. Each refusal is in the report.

`getSelection()` is the page's one text selection, the user's and the scripts': its ends are where the user or a script put
them, `toString()` is `SelectedText` (or the selected part of the focused field), and a `Range` of `createRange`,
`new Range()` or `getRangeAt(0)` moves with the document as in browsers and, while it is the selected one, the selection
with it. A field that takes the focus takes the selection, which then has no range (Chrome's has the field's place), and the
focused field's selection goes when a script sets or clears the page's. `selectionchange` is told once to the document for all
changes before it, but not for a field's own selection. Selected text has one line break between paragraphs where Chrome's has
two, and is as written whatever `text-transform` says; `selectstart` does not fire. A range in white space that is not shown
has no box, where Chrome gives one without a width.

`elementFromPoint` and `elementsFromPoint` look at the page as it would be painted now, without what is `inert` or behind a
modal dialog, whose backdrop answers for it; of the shapes of an inline `svg` they give the topmost alone.

`ResizeObserver` and `IntersectionObserver` measure in a frame, after its animation callbacks, and only when the layout, a
style or a scroll offset changed. Sizes come first: a callback that resizes what is deeper in the document is told again in
the same frame, any other size waits for the next one and the window hears of it (`ResizeObserver loop completed with
undelivered notifications.`). An `IntersectionObserver` takes `root`, `rootMargin`, `scrollMargin` and `threshold`; it
compares upright boxes, so what a rotated clip leaves is approximate, and `trackVisibility` and `delay` do nothing. What a
closed `details` hides is neither in view nor measured.

`MutationObserver` hears of `childList`, `attributes` and `characterData` with their old values, of a node or its
`subtree`, one record for all that one call puts in and takes out, in a microtask in the order the observers were made. A
node that left a watched subtree is heard until then. What an observer watches is held until it disconnects.

`CSS.supports` answers for what this renderer reads, not for what Chrome does. An idle callback runs in the time an update
has left, a frame after it was asked for, with a deadline of at most 50 ms. `crypto.randomUUID` is made from
`IWebHost.FillRandom`.

Popovers (`popover` of `auto`, `hint` or `manual`) open by `showPopover`, `togglePopover` and the buttons' `popovertarget`
and `commandfor`, over the page and in one order with the modal dialogs. `beforetoggle` can keep one closed, `toggle`
tells of all changes since the last one. An `auto` popover closes those it does not stand in, a `hint` only other
hints; Escape closes the one on top, and a press and release outside closes those it is outside of. At most 1,000 are open
at once. They stand where their style puts them: `anchor()` positions are left out, and Tab does not go from the button
into its popover. One whose `popover` attribute changes while it is open closes without `beforetoggle`.
`command` also opens and closes a dialog (`show-modal`, `close`, `request-close`) and tells of a page's own commands.

An `on<event>` attribute is compiled when its handler is first asked for, with the element, its form and the document
in scope; an error stands at its element. An attribute of an event outside the DOM surface never runs and is reported.

`localStorage` and `sessionStorage` hold 5 Mi characters each (`QuotaExceededError` past it), as in Chrome. `sessionStorage` is the
window's, shared with its frames of the same origin, and lasts as long as the `WebPage`. `localStorage` of a web page is in the `WebStorage` of
`WebPageOptions.Storage`, one object for all pages of a program: an area for each site of the top page and origin, 20 MiB for a site and
50 MiB in all. The site that has the most gives room, by the area that no page shown uses and that is unused for longest. Each change goes to the storage's
`IWebStorageKeeper`, if it has one, which writes it later, and to the other pages of the same site and origin as a `storage`
event, in a turn of their own. 1,000 of these events or 16 Mi characters wait for a page at most. Changes of `sessionStorage` are told in the window alone. Without a `WebStorage`, and always for a page file, `localStorage` too is the `WebPage`'s own.
Leaving the page (`location`, `click()` on a link) and
`navigator.clipboard.writeText` or `execCommand('copy')` need user activation: a button pressed or released or a key
other than Escape and the modifiers in the last five seconds. The page is left when the script and the input it runs
for have ended, for the last address given, a clicked link's own among them, and that uses the activation up. Setting
a part of `location` leaves it too. A refused navigation is reported; a fragment of the page needs none.
`IWebHost.SetClipboardText`, `ShowAlert`, `ShowConfirm`, `ShowPrompt` and `SaveFile` are the host's part. A script waits in `alert`,
`confirm` and `prompt` until the host's message box closes, and at most ten of them together are shown until the user acts on
the page; the rest are cancelled, as are all questions of a host that does not ask. A prompt's text is cut at 65,536 characters.
`window.open` with an address raises `NavigationRequested` for a new window, as a Ctrl+click does, once the script and its
input have ended; it opens nothing itself and always returns null. It needs user activation and uses it up; without it, and
without an address, it is refused and reported. For `_self`, `_parent` and `_top` it leaves the page as `location` does.
`window.print()` raises `PrintRequested`, once for each activation; a host that does not listen is reported, and `beforeprint`
and `afterprint` do not fire. Nodes a script makes are counted against the
task's allocation cap, and a document's nodes are measured with the live heap wherever a script holds one of them,
with the custom properties of its elements and the style attributes and sheets the style engine keeps parsed. A member that walks
nodes counts each as a step of its task, selector queries through the matcher's meter, so a walk over a large document
reads the clock as a script's own loop does; a layout a script forces is followed by the deadline check. A new member
keeps to this: `Walk` and `Elements` for a subtree, `Heap.Step` in a loop over siblings, ancestors or a list,
`ChargeCss` before CSS text is parsed. A member starts with 512 KiB of native stack left at least, and a layout from
inside a script with 1 MiB, else the script gets a `RangeError`; a walk that recurses over elements stops at
`WebLimits.MaxTreeDepth`, since scripts nest them deeper than the parser does.

CSS animations and transitions run when the host sets `WebPageOptions.RunsAnimations`: `Update()` moves them to
`IWebHost.Now`, at most sixty times a second, and fires `transitionrun`, `transitionstart`, `transitionend`, `transitioncancel`,
`animationstart`, `animationiteration`, `animationend` and `animationcancel`; `NextWake` tells of the next frame and is null once
nothing moves. An animation of colours, opacity, shadows or transforms paints again without a layout. A capture leaves the option
off, or sets `PrefersReducedMotion`: a transition's change and the end of an animation that fills forwards then show at once,
and no event is raised. A transition starts from what the page showed, so none starts before its first frame.

Timers and animation frames run in `Update()`, against `IWebHost.Now`: the events queued and the timers due by then, in
order of due time and of scheduling, then what a frame brings: `resize`, `scroll`, media queries that turned, and the
animation frames asked for so far, then what observers measure. Each is a task with its microtask checkpoint. What they schedule waits for the next
update, so a callback that reschedules itself with no delay cannot hold the page, and once an update's tasks have taken
8 ms the rest wait too, so that the host paints and passes on input in between. The next update begins with the kind of task
that had no time, so tasks without end of one kind never hold up another. Answers of requests, `async` scripts and those a
script put in run in the order in which they were read. Nested timers and intervals are held to
4 ms after five levels, as browsers do. `NextWake` says when the host should update next (now while an event, an
animation frame or an idle callback waits), or null, as it does once the page stopped updating.

No script holds the page (D10):

- A task ends after `ScriptLimits.TaskTimeout`; one dispatch is one task, whatever the number of its listeners.
- Until somebody clicks or presses a key in a page, its tasks have `WebLimits.LoadingTaskTimeout` (three times that): nobody
  works with it yet, the bundles of an application start at once, and many make their parts only after the load event, where a
  task that is ended leaves them out for good. Until the load event they also count by half below. Tasks of its frames have
  that time too while the page loads, but not those of a frame that comes to a page that is there. It ends with the first task
  that was ended, and once the scripts ran for five times as long in all.
- The time of a layout that scripts made necessary is theirs too.
- Scripts that ran for more than half of the last ten seconds have their timers and frames held to one task a second. Past
  four fifths of it, or after three tasks ended by the deadline in ten seconds, they are stopped for good: links, fields,
  scrolling and selection go on without them. Both are reported.
- While a script runs, input the host dispatches and a load that finishes wait for its end, and `Update()` gives null: a
  host whose message box runs a message loop, or that calls the page from `NavigationRequested`, cannot get into a running
  script. Input waits for the page it was made on, and counts as the user's action from when it was made. The time in the
  message box is not the script's. A page unloaded or disposed meanwhile is gone at once for its
  script, and closed when the script ends.
- An exception that is no script's, a fault of this library or of a host's callback, stops the page's scripts and is
  reported as `InternalError: …`, with the exception's full text on the scripts' console, instead of reaching the host.

### Events

A trusted event goes from the window down to its target and back up, with `preventDefault`, `stopPropagation`, `once`,
`passive` and handlers that return false; `dispatchEvent` and the constructors of the event interfaces (`Event`,
`CustomEvent`, `MouseEvent`, `KeyboardEvent` and their kin) let a script make its own. `window.event` is the event being
dispatched, for functions called without it. The page fires, in Chrome's order:

- for the pointer: `pointerover`, `pointerenter`, `pointermove`, `pointerdown`, `pointerup`, `pointerleave`, `pointerout`
  and the mouse events after each, `click`, `dblclick`, `contextmenu` (after the button is up, as on Windows), `wheel`;
  `setPointerCapture` keeps them at one element while a button is down, which hears `gotpointercapture` before the next
  of them and `lostpointercapture` when it ends. In a disabled control only the pointer events come, and an event whose target
  a listener took out of the document goes to what held it;
- for keys: `keydown` and `keyup`; a cancelled `keydown` types nothing and does nothing. Space clicks when it goes down;
- for fields and forms: `input`, `change`, `submit`, `reset`, `select` after a script selected another part of a field's
  text or the user a part that is not empty; a click toggles a checkbox before its listeners run, and
  cancelling it toggles it back; Enter in a field clicks its form's submit button, but for a drop-down, which opens,
  and a color or file field, which it clicks;
- `focus`, `blur`, `focusin`, `focusout`; `cancel` and `close` of a dialog, `beforetoggle` and `toggle` of a popover, `command`, `toggle` of a `details` that opened or
  closed, or that markup, `innerHTML` or a clone made open; `scroll`, `resize`,
  `hashchange`, `popstate`, `message`, `selectionchange`; `pageshow`, `pagehide`, `visibilitychange` and `unload`; `load` and `error` of an image, a `link` or a script file that a script put in, `DOMContentLoaded`, the window's
  `load` once the images, sheets and scripts its scripts asked for are read; and the window's `error` for what no script caught, which keeps an error it cancels out of the report, as `unhandledrejection` does for a promise that nobody took (`rejectionhandled` when somebody does later).
  Neither tells of a promise that a script of another origin rejected; the report has it, as it has those past the 4,096 tasks that may wait.

Not fired: `beforeinput`, `keypress`, `auxclick`, and `beforetoggle` and `toggle` of a dialog opened as one.

## Report

`IssueCount` changes when the page met another issue, so that a host knows when to read the report again. `WebPage.Report` lists what the loaded page could not show as a browser would (D4), deduplicated by kind and message
with a count and the first location (`file:line:column`). `NotShown` items change what the page looks like:
unsupported CSS, unsupported elements (`iframe` without a network, `video`, `audio` with controls, `canvas`, `object` without a picture or other content, `embed`, `math`),
web addresses not loaded, with the reason, missing or refused files, a script without its end tag, scripts and handler attributes of other events not run, script
errors (`TypeError: …` at the place in the page or script file), and limits reached. `Ignored` items are read and have no visible effect: vendor-prefixed duplicates,
`@page`, `@media print` (both count when a book is laid out on pages). `ReportClassification` holds each issue's badge (`Css`, `Html`, `Network`, `File`, `Script`,
`Limit`, and `LocalNetwork` for what a host can offer the user to allow for the page's `Origin`) and message; the ignored properties are `CssProperties.Ignored`. Items of the document's own elements come
first in document order, then what the scripts ran into in the order it happened (each name and message cut to 500
characters, the first 256 different ones kept and the rest counted together), then the style sheets', then layout's. A font file that was
asked for and not shown is there with its reason.
`scrollbar-width` is not supported: a text area keeps room for a scrollbar of 15 px, where Chrome keeps about 10 for `thin`
and none for `none`.

## Command

`tests/Darkraise.Web.Command` builds `darkraise-webpage`, which loads a local page as a host does, on any system, and prints
its boxes, its text, the page as Markdown, a script's value or the report. Its README has the options and exit codes. `tools/webview/layout_fuzz.mjs` compares its boxes with
Chrome's on random documents (`src/Darkraise/Layout/README.md`, "Compared with Chrome").

## The network

A page has no network unless its host gives it one. `HttpPageNetwork` (`Networking/`, `System.Net.Http` alone) is the one that
reaches web servers; a browser makes one and shares it between its pages, because it holds their cookies and answers:

```csharp
using var network = new HttpPageNetwork(new PageNetworkOptions { Languages = ["en-US", "en"] });
network.ImportCookies(saved);                                          // those of the last run
network.ImportStrictHosts(savedHosts);                                 // and the sites that want https alone
var options = new WebPageOptions { TextMeasurer = measurer, Network = network };
...
Save(network.ExportCookies());                                         // records, for a JSON file in the user's profile
Save(network.ExportStrictHosts());
```

`SendAsync` gives an answer once its headers are there; the body arrives while it is read, and a failure is a
`NetworkFailure` with a sentence for the user, never an exception but that of a cancel. It speaks HTTP/1.1 and HTTP/2, undoes
gzip, deflate and brotli in up to 2 layers, leaves lines out of an HTTP/1.1 head that are no headers, uses the system's proxy
servers (never for this computer) and tries a server's IPv6 and IPv4 addresses in turn. Each redirect is a step of its own, with
the checks, cookies, cache and `Referer` of the server that it leads to. A body that is cut off gives a failure together with the
bytes that came (`NetworkContent.Bytes`).

**Refused**, at each step:

- addresses that are not http or https, and the ports of other protocols (the Fetch standard's list);
- http parts of an https page (`RefusedInsecure`), but its images are asked for over https instead; a link may lead from https to
  http, unless the server has said `Strict-Transport-Security`: see Https alone;
- this computer and the local network, for a page of the internet (`RefusedLocalNetwork`). The address that the socket
  connects to decides, not the name, and connections there are never shared with such pages. This computer's own addresses of the
  internet count, and with IPv6 those beside them. Behind a proxy the name decides, and a lookup can only add to the refusals.
  The user's own requests and local pages reach it, but a request of the user that a server of the internet redirects there ends
  (the host can load the address it failed with, once the user has said so); the way back to the local server that the user opened is
  free, for one that signs in on the internet. So does an origin that the host has passed to `AllowLocalNetwork` at the
  user's word, until `Clear`;
- a certificate that the system does not trust (`Certificate`), and TLS before 1.2 (`NoEncryption`, as a server that speaks no
  TLS). Nothing gets past it. Nothing is fetched to
  check one, because the certificate says from where: a server that forgets to send its intermediate certificate fails. Whether one
  was revoked is asked when the host program wants it: see Revoked certificates;
- an answer of another origin that a script may not read (`RefusedCrossOrigin`), and a redirect that it does not want or that
  leads a request with a question before it astray (`RefusedRedirect`): see Other origins;
- the methods `CONNECT`, `TRACE` and `TRACK`, and headers that only a browser writes (`Host`, `Cookie`, `Origin`, `Sec-*` ...).

**Other origins** (`HttpPageNetwork.CrossOrigin.cs`, `CrossOriginRules`) are asked as the Fetch standard says, by the
request's `Mode`, `Credentials`, `Redirect` and `ReferrerPolicy`, at each step again. A request with `Cors` that a form could
not send is preceded by a question (`OPTIONS`), whose answer is kept for the page's site for as long as it says, two hours at
most, and holds for all the methods and headers that it names (`AgreementCache`). The network decides, whoever asks: a request of a script (`NetworkDestination.Fetch`) gets no more of
an answer than the script may read, so an `Opaque` one has neither status nor headers nor body, nor its last address or that it was redirected. Any other destination gets the
whole answer with its `Type`, for the page to use and never to show a script.

**Cookies** (`CookieJar`) follow RFC 6265bis: `Secure`, `HttpOnly`, `SameSite` (`Lax` when nothing is said; `None` needs
`Secure`), the `__Host-` and `__Secure-` names and, as its successor
(draft-ietf-httpbis-layered-cookies) adds, `__Http-` and `__Host-Http-`, 400 days at most, and no cookie for a public suffix such as `co.uk`. What a
redirect gets depends on the page that asks and the server it leads to, as in Chrome, not on the servers between. `Set-Cookie`
is not among an answer's headers. A cookie that says no `SameSite` also goes with another site's form in its first two minutes.
When there are too many in all, those that pages of other sites have set go first, and then those of the site with the most.
Cookies are in memory alone; the host saves those with an expiry, which sign the user in and so need the care of passwords.
`GetScriptCookies` and `SetScriptCookie` take the page of the script with that of the window: in a frame of another site only cookies with
`SameSite=None` are there.

**Https alone** (`StrictHosts`, RFC 6797). A host that says `Strict-Transport-Security` over https is asked over https in place of
http until its word ends, two years at most, with its own port and with the hosts under it when it says so; no certificate fault of
it can be passed over, as of no other. The first such header of an answer counts, and one that breaks the grammar or names a
directive twice says nothing. Numbers are left out. The standard has every answer say it; here only the page in the window does,
because the parts of a page could fill the list with names, or write a number that knows the user again into it. 2,000 hosts are
kept; one more pushes out one of the site that has the most of them. Another part of an https page than an image is refused
over http whatever its server has said, as the Fetch standard has it, so that no page learns where the user has been. The list is
in memory; the host program saves it, as private as the cookies, and `Clear` forgets it. Of a saved list the last 2,000 are taken.
What the answer to a request from before `Clear` says is not taken, neither here nor by the cookies.

**Revoked certificates** (`PageNetworkOptions.ChecksRevocation`, off by default; `RevocationLists`, `RevocationList`). Once the system
trusts a certificate, an authority has signed the address in it at which the list of revoked ones is. The network reads that list as
it reads anything else: http alone, redirects too, 16 MiB and a minute at most, no cookies, and never from the local network. The list
counts when its authority has signed it, its date has not passed, everything in it that has to be understood is (RFC 5280 §5), and it
is for the certificate: an authority may split its list, and a part names the addresses it is at and whether it has servers or
authorities alone (§6.3.3). A list serves all certificates of the authority that name it. After 12 hours it is read again, and the old
one serves until the new one is there or its own date comes; one that could not be had is asked for again
after 10 minutes. A new connection waits for a list that is not there before its first request, two seconds at most from the moment it was first asked
for; without it the connection goes on, as in other browsers, and a list that comes later counts for the next connection. The servers of an authority learn that one of its many certificates was met, and not
which. Not looked at: servers of the local network, certificates without an http list, and authorities that were added to the
system's, which Windows tells apart (`StoreName.AuthRoot`) and other systems only for those of the user's own store. OCSP is not
asked: it tells the authority the site, and large authorities have ended it. The system's own check is not used,
because it goes past the refusals above: on Linux .NET follows redirects to any server.

**The cache** (`AnswerCache`) keeps answers to GET in memory (RFC 9111, as a private cache): for the site in the window alone, so
that no site learns what another has loaded, apart for each page without an origin (`WebOrigin.OpaqueId`), and apart for requests without cookies. An answer is kept once its body was read
to its end, a redirect at once; `Vary`, `Age`, `Expires`, `no-store`, `immutable` and the usual guess from `Last-Modified` count,
an old answer is asked about with its `ETag` or date, and a POST makes its address forgotten, with the answers that are still on
their way. `NetworkCacheMode` has the
ways to use it: `Default`, `PreferKept` for back and forward, `Revalidate`, `Reload`, `NoStore` and `OnlyKept`.

**Limits** (`PageNetworkOptions`, read when the network is made):

| | Default |
|---|---|
| To connect; from the request to the answer's headers; between two parts of a body | 15 s, 30 s, 30 s |
| The last two for a request of a script | 5 min |
| The body of a page or of a part of one (`PartTimeout`; not a file to save, nor a request of a script) | 15 min |
| Redirects | 20 |
| Connections to one server | 6 |
| Headers of an answer | 300 KiB |
| Cache; one body in it | 64 MiB, 8 MiB |
| Cookies of a site; in all | 180, 3,000 |

Fixed are 256 open requests (128 for the page in one window and its parts, 32 kept for the user), 512 connections, 32 name
lookups at a time (8 for a page, 8 kept for the user), 5 minutes of waiting for a request's place, 65,000 characters of an
address, 200 headers or 128 KiB of them from a page, and 4,096 bytes of a cookie. The size of a body is the reader's to limit
(`NetworkResponse.ReadAsync`), but a compressed one, also a file to save, ends with `NetworkFailure.TooLarge` where it has become
larger than 1 GiB and than 50 times what has arrived.

`WebTextDecoder` reads text as the web does: a byte order mark comes before the server's `charset`, and labels mean what the
Encoding standard says. Hong Kong's characters in Big5, JIS X 0212 in EUC-JP and a few rare Japanese ones become U+FFFD.
`public_suffixes.bin` is the Public Suffix List with its private part; `tools/webview/public_suffixes.py` writes a new one.

**Requests of scripts.** `fetch`, `XMLHttpRequest` and `navigator.sendBeacon` go through the page's `ScriptRequests`. A
`ScriptExchange` is one request: the network works for it on any thread, and what comes waits until the page's next update,
where the script hears of it in a task of its own (`DomBindings.Fetch.cs`, `DomXhr.cs`). A body is read 1 MiB ahead of a
script that takes it as a stream, up to `WebLimits.MaxResourceBytes` for one that is read whole, and its request ends when the
answer is collected. 64 run at once (`WebLimits.MaxScriptRequests`) and 4,096 wait. One may take 30 minutes
(`WebLimits.ScriptRequestTimeout`), unless the script goes on reading a stream. All end with the page or its scripts, but a
beacon and a request with `keepalive`, which are at most 64 in a window with 64 KiB of body together, its frames included, and have 30 seconds after the page is gone. A script
learns that a request failed and never why; the report has the reason and the address without its user, query and fragment.

A synchronous `XMLHttpRequest` fails with a `NetworkError`, because nothing here waits for the network. A stream that is sent
is read to its end first. The name and password of `open`, or of its address, answer one 401 that asks for `Basic`, from the
page's own origin only. A `blob:` address answers a `Range` header with a 206 (`ByteRange`).

**Streams** (`DomStream`, `DomByteStream`, `DomWritable`, `DomTransform`, `DomPipe`) are the Streams standard's, with byte
streams, `pipeTo`, `pipeThrough`, `TextDecoderStream`, `TextEncoderStream`, `CompressionStream` and `DecompressionStream` (gzip,
deflate and deflate-raw). A body and `Blob.stream()` are byte streams. A buffer that is handed over is not detached, because the
engine has no detaching. A script can lead one stream or signal into the next without end, so what goes from one to the next takes
the way of `DomBindings.Chain`: a few steps call each other, the rest wait for their turn, and no chain is too long for the stack.

**What waits** for a promise (`DomBindings.After`) or for a task (`DomBindings.QueueTask`) is a closure, which the heap walk does not
see into: what it holds of a script is named beside it and counts for the scripts' memory. What a script can start without end
asks `HasRoomForTask` first, which has the number of the requests that may wait. A list of headers has at most 4,096.

Not there: HTTP sign-in of a page (a 401 is shown, and a name and password in an address are dropped).

Tests use `PageSites` (`tests/Darkraise.Core.Tests/Web/Networking`): names, public addresses, TLS and a proxy, all on 127.0.0.1.
