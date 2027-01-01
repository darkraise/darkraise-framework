# Darkraise Browser: contracts and window states

Phase 0 of `docs/dforge/plans/2026-12-31-webview-browser.md`. The types are in code, `src/Darkraise/Web/Networking` and
`src/Darkraise/Web`; this page holds the rules that the lanes share and that no signature shows.

## The seam

```
Browser window -> WebView -> WebPage -> IPageNetwork   http and https (null by default: no network)
                                     -> IResourceLoader local files and data:, as today
```

- `WebPageOptions.Network` is null unless a host sets it. With null, every behaviour and message of today stays.
- `HttpPageNetwork` (loader lane) is the only implementation in the product. Tests of the page use a fake.
- `IResourceLoader` never gets a web address, and `IPageNetwork` never a local path or a `data:` URI.

## Who enforces what

| Rule | Where |
|---|---|
| Redirects, cookies, cache, compression, time limits | network |
| Certificates: a bad one fails, with no way past it | network |
| http parts of an https page fail, at each redirect too; `Document` is exempt, and an `Image` is asked for over https instead | network, `RefusedInsecure` |
| The local network: decided from the address the socket connects to, not from the name; refused too where a server of the internet redirects a request of the user, but for the way back to the local server the user opened | network, `RefusedLocalNetwork` |
| Schemes and ports it does not open, at each redirect too | network, `RefusedAddress` |
| Cutting the referrer for its receiver | network |
| A web page's reference to `file:` or a local path is refused | page, when it resolves the reference |
| Size of a part of the page, `WebLimits.MaxResourceBytes` | page, through `NetworkResponse.ReadAsync` |
| A style sheet needs `text/css`, except in quirks mode from the same origin; `nosniff`; a script of an image, audio, video or CSV type does not run | page |
| Other schemes (`mailto:`, `tel:`): one for each click or key press, escaped for a command line | page |
| The same: whether the user wants it | browser asks, then gives them to the system |

**Local network** means loopback, private, link-local, unique-local, carrier-grade NAT, unspecified, multicast and
broadcast addresses, also when an IPv6 address carries an IPv4 one (mapped, 6to4, NAT64), and the addresses that this
computer itself has, with the IPv6 ones beside them. Allowed: a request without an
initiator, one whose initiator has `IsLocalNetwork`, and an origin the host has allowed with
`HttpPageNetwork.AllowLocalNetwork(WebOrigin)`, which lasts as long as the network object. Everything else fails.

**A page's identity.** A page loaded from the web has its final address and `WebOrigin.Of` it. A local file and markup have
an opaque origin and `IsLocalNetwork: true`. A page keeps one `NetworkInitiator` for its life.

**Site** is the registrable domain by the Public Suffix List with its private part, and the scheme. It decides `SameSite`
and which `Domain` a cookie may name. An address given as a number is a site of its own.

## Navigation

- One way in: `WebPage.LoadAsync(WebNavigation, CancellationToken)`. `LoadAsync(string path)` and `LoadHtml` stay.
- One way out: the page raises `NavigationRequested` and does not load by itself. The host answers with
  `LoadAsync(e.Navigation)`, opens a tab when `NewWindow` is set, or does nothing.
- An address that differs from the page's only in its fragment is no load, unless the method is POST.
- Forms: `FormSubmission.Create(form, submitter, page)` gives a `WebNavigation` for GET and POST with the three
  encodings (`application/x-www-form-urlencoded`, `multipart/form-data`, `text/plain`), `formaction`, `formmethod`,
  `formenctype`, `formtarget` and `accept-charset`. Without a network a form is reported as today.
- A web page's address with a scheme of one letter is a drive to the system: it is refused as a file is.
- The token given to `LoadAsync` ends the load alone: once the page is there it ends nothing.
- A load result with a 4xx or 5xx status and a body is a loaded page. 204 and 205 leave the page shown as it is.
- A page saves one file for each act of the user (a button or a key going down, or an address given), and one without any. The page
  refuses the rest, by whatever way it leads there: `ResourceFailure.Download` without an answer, which keeps the page shown. The
  browser asks before it saves a file that the user did not lead to (`WebDownloadRequestedEventArgs.IsOfUser`).
- What is shown: HTML and XHTML; text, JSON, scripts, CSS and XML as plain text; an image alone. A `Content-Disposition`
  of `attachment`, or any other type, is a `Download`.

**History** belongs to the `WebPage`: one list for the whole life of the page, documents and `pushState` entries together,
50 at most. An entry has the address, title, scroll position, the state of `pushState` (kept as data, because the script
engine that made it is gone after a load) and the body of a POST, which is sent again only after the host agrees.

```csharp
bool CanGoBack { get; }   bool CanGoForward { get; }
int BackOffset { get; }   int ForwardOffset { get; }  // what a Back and a Forward button give GoAsync; 0 for none
IReadOnlyList<WebHistoryEntry> History { get; }   int HistoryIndex { get; }
Task<WebLoadResult>? GoAsync(int by);             // null: no such entry, or an entry of this document
WebNavigation? NavigationTo(int by);              // the same entry for another WebPage that takes this one's place
event EventHandler? HistoryChanged;
```

Back and Forward pass over entries that a page left by itself before any click or key press on it, as in Chrome, so that no
page can hold the user. `GoAsync` with another offset, and `history.back()` of a script, go exactly where they say, but for a web
page's step to a local file, which is refused: only the user goes back to one. A page has the user asked once for each act whether a
form is sent again.

While a load that the user began is under way, a script's navigation, form or step in the history and a refresh lead nowhere
and raise nothing, unless a click or a key press since then led to it. A page's own loads replace each other as before.

A host that makes its page anew, because `Network`, `RunsScripts` or another option changed, gives the new page
`NavigationTo(by)` of the old one: the entry with its `Initiator`, `Referrer` and form, and with its state, fields and scroll
position. It asks the host about a form there and then (null: it said no, or the entry is not kept any more, and the old page stays), and the new page's history
begins with a copy of the entry. A new navigation to the entry's address would count as the user's own: never do that.

What an entry keeps goes back to the origin it came from alone. When its address leads to another origin since, that page has
an entry of its own without it. A field that was of type password once is never kept.

`history.back()` of a script crosses documents through the same list. Going back loads with `NetworkCacheMode.PreferKept`.

## Loading

- `WebPage.Progress` and `ProgressChanged` tell a `WebLoadProgress`; the event comes on the owner thread, at most once a
  frame. `StopLoading()` ends a load: before the document is there the old page stays, after it the page keeps what it has.
- In phase 1 a page appears when its style sheets, scripts and image headers are there or have failed, as today; the
  network's time limits bound the wait. Phase 3 shows it as soon as there is something to show.
- Every file is asked for once while a page loads. An image's encoded bytes are kept for its decode, which today reads the file
  again. Once the page has loaded, a script that is named again goes to the network, whose cache follows `Cache-Control`.
- Nothing waits for the network on the owner thread or blocks a thread of the pool while it waits.

## Phase 1: who writes where

| Lane | Files |
|---|---|
| Loader | `src/Darkraise/Web/Networking/**` but the contract files, their tests, a local test server |
| Page | `src/Darkraise/Web/**` but `Networking/` and the form files; then history, progress and the new members of `WebView` |
| Forms | `FormSubmission*.cs`, `WebPage.Submissions.cs`, `DomBindings.FormData.cs` where it shares the entry list |

A contract file changes only through the session that runs the lanes.

`HttpPageNetwork(PageNetworkOptions)` options: user agent, languages, `Do Not Track` off, connect, answer and idle time
limits (15, 30 and 30 seconds; 5 minutes in place of the last two for a script's requests), 20 redirects, 6 connections a server for HTTP/1.1, cache size (64 MiB, 8 MiB an answer),
300 KiB of answer headers, 180 cookies a site and 3,000 in all, and where cookies are kept (memory alone by default; the
browser saves those with an expiry in the profile).

## The browser window's states

One tab is in one state. The title, the address bar and the buttons follow it; the page area shows one thing.

| State | Page area | Address bar | Title | Reload/Stop |
|---|---|---|---|---|
| **Empty** | start page: search box, bookmarks, recent files | empty, focused | New tab | off |
| **Loading** | the page before stays until the new one is ready; a thin progress line on top | the address asked for; that of the page before again after Stop | that of the page before, or the host's name | Stop |
| **Loaded** | the page | the final address; a lock for https, "Not secure" for http, "File" for local pages | the page's, or its address | Reload |
| **Failed** | error page: what happened, in one sentence; the address; Try again | the address asked for | the host's name | Reload |
| **Certificate error** | error page without a way past it: "This site's certificate is not trusted", the reason, Go back | the address, "Not secure" in the error colour | the host's name | Reload |
| **Offline** | error page: "You are offline"; loads again by itself when the connection returns | the address asked for | the host's name | Reload |

- `NetworkFailure` picks the page: `Offline`, `Certificate`, all others **Failed** with a sentence of their own.
- `RefusedLocalNetwork` for the page itself is **Failed** with "Open anyway", which loads the address as the user's own.
  For a part of a page it is a line in the "could not show" panel with "Allow for SITE", the site of the page that was
  refused; it does nothing once another page is shown. "Clear browsing data" takes the permission back.
- A failed load is an entry of the history, but for the https address that http takes the place of. Error pages are the browser's own controls, not HTML, so no page can imitate
  their buttons with script access.
- Going to an http address says "Not secure"; a typed address without a scheme tries https first and then http.
- A 4xx or 5xx answer without a body is **Failed** with its status.
- A download leaves the state as it was before the load and shows in the downloads list. In a tab opened for it alone the
  tab closes.
- Stop during the first load of a tab gives **Empty** with the address kept in the bar.
- A page below the start page or a page of the browser runs on. Below the start page it leads nowhere, asks nothing and
  saves nothing, and Back leads to it; a load that was begun there is given up.
- What a click agrees to on the word of a page ("Open anyway", the question bar) counts half a second after it appeared
  unchanged, and only when no mouse button, Enter or space has been held since.
- The focus is in the address bar of an empty tab, else in what the page area shows. It moves when the tab or the area changes,
  but never away from a user who types in the address bar.
- A page whose layout took too long (`Report` says so) is **Loaded** with a bar: "This page stopped updating", Reload.

## Phase 2: the program

`samples/Darkraise.Browser` (`darkraise-browser`, NativeAOT, `net11.0-windows`), built like `samples/Darkraise.WebViewer`.
The viewer keeps its behaviour; what both use moves to `samples/Shared/WebViewer`.

| Folder | Holds | May use |
|---|---|---|
| `Model/` | everything that decides: tab state, what a typed text means, stores, downloads, texts of error pages | core alone, no control and no Windows call; each class is tested on Linux |
| `Views/` | controls that show the model and pass the user's actions to it | Win32UI, `Model/` |
| `Capture/` | the made-up browser of `--capture-states`, for `tools/capture.sh --browser`; `dotnet publish` leaves it out | all of them |
| `Platform/` | the shell, file dialogs, `CryptProtectData`, whether the computer is online | Windows |

- **One tab, one `WebView`**, made when the tab is first shown. All tabs share one `HttpPageNetwork`. A closed tab's view is
  disposed. A tab of the background loads, and its scripts run.
- **A typed text** is an address when it has a scheme the browser opens, is a path of this computer, or is a host name with
  a dot, a port or `localhost`, and has no space; all else is a search. Without a scheme https is tried first, and http only
  when nothing answers there, also after Reload; a bad certificate never leads to http. `javascript:` and `data:` typed or pasted
  are searches. A path of another computer (`\\server\share`) is refused and never sent to a search. What is dropped, picked or
  given on the command line is an address, a file or nothing, never a search. Enter in an untouched address bar loads the
  address itself, however long, and in an emptied one brings it back.
- **Search:** DuckDuckGo by default; Google, Bing or an address with `%s` in the settings.
- **Other schemes** (`mailto:`, `tel:` and the rest) ask first, name the program's scheme and the site that asks, and need the
  user's click. The system never gets a path, `file:`, a scheme of one letter or raw text of a page.
- **Messages of a page** (`alert`, `confirm`, `prompt`) name its site in the caption, and only the page that is seen shows them; for
  any other the script goes on as after a cancel.
- **Local files:** the user opens them (button, drop, command line, recent files, address bar). No web page does.
- **Downloads** go to the user's downloads folder, or are asked for by a setting; they are written to a `.part` file next to
  the target and renamed at the end, never over another file; one that stays held by another program keeps its `.part` name and
  says so. A file that the page made itself goes the same way. A finished one opens only by the user's click. One that Windows
  can run asks "Run this file?", and one of a kind that is not known to be a document "Open this file?". Each file gets the mark of the web (`Zone.Identifier`) with its address.
- **The profile** is `%LOCALAPPDATA%\Darkraise\Browser`: one JSON file a store (`settings`, `bookmarks`, `history`, `downloads`,
  `recent`), written to a temporary file and then renamed; a file that cannot be read is kept as `.bad` and the browser starts
  without it. Cookies with an expiry are one more file, encrypted for the user with `CryptProtectData`. The history holds
  10,000 entries and 90 days, and a page that leads on by itself takes the place of the one before. "Clear browsing data" removes
  history, cookies and the cache, and says when the disk kept some of it. The end of the browser waits for the profile, and no
  longer than a few seconds for downloads. Nothing is sent anywhere.
- **Tabs that a crash left** are offered until the user answers, also over a further crash or a normal end, and all of them come
  back. A second browser on the same profile leaves them alone.
- **Keys:** Ctrl+T, Ctrl+W, Ctrl+Shift+T, Ctrl+Tab, Ctrl+Shift+Tab, Ctrl+1 to 9, Ctrl+L, Alt+D, F6, Alt+Left, Alt+Right, F5,
  Ctrl+R, Ctrl+F5, Escape (stop), Ctrl+F, F3, Ctrl+D, Ctrl+H, Ctrl+J, Ctrl+O, Ctrl+plus, minus and 0, Alt+Home, F11. A page
  sees a key only when it is not one of these. An open menu, popover or dialog has them before the browser.
- **Names a page chooses** (titles, file names, addresses) are shown as text of one line without control or direction marks;
  a host with letters of other scripts is shown in its `xn--` form when it mixes them or has a sign that looks like a slash, a dot
  or another mark of an address. A host too long for its place is cut at its front, so that the site's own name stays.

## Phase 3: what sites need from the engine

`showPopover`, `AbortController` and one area of storage for each origin were there before. Without `WebPageOptions.Network` a
page behaves as it did, and so does every page of a local file: it is shown once, when all its files are there.

### A web page appears early

- It is shown when its document has arrived and the style sheets named in its head are read, or 3 seconds after the document
  came (`WebLimits`), whichever is first. A sheet that comes later restyles the page. Images, frames and scripts do not hold it.
- `LoadAsync` ends when the page is shown. The progress goes on until its files are there, `StopLoading()` ends the rest and
  keeps the page, and `WebPage` tells when all is there, which a capture waits for.
- Scripts run in the order of HTML: a classic one once it is read, those before it have run and the sheets before it are
  read; `async` as soon as it is read; deferred ones and modules in order after the classic ones, then `DOMContentLoaded`; `load` when
  images and frames are there or have failed. Until a script has run, the page shown is the whole parsed document.
- Between two scripts the host gets its turn, so that input is taken and frames are painted. A long script is read into code off the owner
  thread. One that is slow to arrive holds only those behind it.
- Fields, scroll position, selection and focus that the user changed on the early page stay as they are.
- Accepted: a document is parsed once it is whole.

### Requests of scripts

- `fetch`, `Headers`, `Request`, `Response` with `body` as a stream to read, `XMLHttpRequest` (asynchronous alone: a synchronous
  one fails with `NetworkError`, since it would hold the window) and `navigator.sendBeacon`. `EventSource`, `WebSocket` and
  workers stay undefined, so that sites see that they are missing.
- The network enforces, not the page: `NetworkRequest` gets the mode (`NoCors` by default, `Cors`, `SameOrigin`), whose cookies
  go along, what a redirect does and the referrer policy. `HttpPageNetwork` sends the preflight, keeps its answer as long as
  the server says, checks each redirect, and gives a page only what the server lets it read: an answer has a type (basic, cors,
  opaque, opaque redirect), its headers filtered by `Access-Control-Expose-Headers`. `Set-Cookie` is never shown to a script.
- Every rule of the local network, of http in https, of schemes and ports holds for them too, and for the preflight.
- A script learns that a request failed and never why; the report tells the user, without the parts of an address that are secret.
- Limits: `MaxResourceBytes` for a body kept whole, a number of requests at once and waiting for each page, and all that a
  script holds counts to its heap. The requests of a page end with it, but for a beacon and `keepalive`, 64 KiB together.

### Modules

- The engine links modules by the standard: cycles, live bindings, `export * from`, namespaces, `import()`, `import.meta.url`
  and `resolve`, `await` at the top level. It knows no address: a host resolves a name and gives the text.
- The page: import maps, one instance for each address, requests with mode `Cors`, a JavaScript type required, `modulepreload`,
  JSON modules, `import()` from classic scripts and handlers. A module that fails is told with the file that failed. A number and a size
  of modules for each page. A page of a local file runs inline modules alone, as in Chrome.

### Frames

- An `iframe` shows a page of its own: a child `WebPage` with its own document, script engine and history entry, owned by the page that
  holds it, painted into its box, clipped, scrolled and given input by it. At most 3 deep and 30 in a page; others are an
  empty box and an entry in the report. `loading=lazy` waits until the box is near the view.
- `src`, `srcdoc` and `about:blank`, `name` and `target`, `sandbox`, `X-Frame-Options` and `frame-ancestors`, which show a sentence
  in the box in place of the page.
- Frames of any origin are apart: `contentDocument` is null, and `contentWindow`, `parent` and `top` have `postMessage` (with
  the origin checked), `closed`, `length` and `location` to be set where HTML allows it. Same-origin pages that reach into their frame are a known gap.
- A frame's initiator has its own origin and the top page's: cookies of another site go only with `SameSite=None`, storage and
  cache are kept apart by the top page's site, and `GetScriptCookies` and `SetScriptCookie` take the `NetworkInitiator`.
- A frame leads the tab elsewhere, opens a tab, saves a file or asks for another program only after a click or key press in it, and
  one of another origin shows no message box. The address bar shows the top page alone. A web page frames no local file, nor,
  from the internet, the local network. The report of the page names what failed in a frame.
- Keys, Tab, focus, wheel, context menu, selection and copy work inside a frame; find covers frames if that is little work.

### Storage

- `WebPageOptions.Storage` takes a `WebStorage`; null keeps an area for each `WebPage`, as before. It holds `localStorage` by the top page's site
  and the origin, 5 MiB for each and 50 MiB in all, the longest unused first to go. `sessionStorage` is of the tab.
- Another page of the same origin and site hears `storage`.
- The browser has one for all tabs and keeps it in the profile, encrypted as the cookies are, since sites keep sign-ins there.
  "Cookies" in the settings clears both, and says so.

### Who writes where

| Lane | Files |
|---|---|
| Requests | `Networking/**`, `Bindings/DomBindings.Fetch*.cs`, `DomBindings.Xhr.cs` and their helpers |
| Early page | `WebPage.cs`, `WebPage.Scripts.cs`, `WebImageStore.cs`, `PageFiles.cs`, `WebView` where it shows progress |
| Module engine and storage | `Scripting/**`, `StorageArea.cs`, `WebStorage*.cs`, the browser's `Model/` and settings page |
| Modules of a page, after these | `WebPage.Modules.cs`, `WebPage.Scripts.cs` |
| Frames, after these | `WebPage.Frames.cs`, `Bindings/DomBindings.Frames.cs`, the box of an `iframe` in `Layout`, the painter of `WebView` |
