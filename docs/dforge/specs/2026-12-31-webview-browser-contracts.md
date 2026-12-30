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
| The local network: decided from the address the socket connects to, not from the name | network, `RefusedLocalNetwork` |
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
  For a part of a page it is a line in the "could not show" panel with "Allow for this site".
- A failed load is an entry of the history. Error pages are the browser's own controls, not HTML, so no page can imitate
  their buttons with script access.
- Going to an http address says "Not secure"; a typed address without a scheme tries https first and then http.
- A 4xx or 5xx answer without a body is **Failed** with its status.
- A download leaves the state as it was before the load and shows in the downloads list. In a tab opened for it alone the
  tab closes.
- Stop during the first load of a tab gives **Empty** with the address kept in the bar.
- A page whose layout took too long (`Report` says so) is **Loaded** with a bar: "This page stopped updating", Reload.

## Phase 2: the program

`samples/Darkraise.Browser` (`darkraise-browser`, NativeAOT, `net10.0-windows`), built like `samples/Darkraise.WebViewer`.
The viewer keeps its behaviour; what both use moves to `samples/Shared/WebViewer`.

| Folder | Holds | May use |
|---|---|---|
| `Model/` | everything that decides: tab state, what a typed text means, stores, downloads, texts of error pages | core alone, no control and no Windows call; each class is tested on Linux |
| `Views/` | controls that show the model and pass the user's actions to it | Win32UI, `Model/` |
| `Platform/` | the shell, file dialogs, `CryptProtectData`, whether the computer is online | Windows |

- **One tab, one `WebView`**, made when the tab is first shown. All tabs share one `HttpPageNetwork`. A closed tab's view is
  disposed. A tab of the background loads, and its scripts run.
- **A typed text** is an address when it has a scheme the browser opens, is a path of this computer, or is a host name with
  a dot, a port or `localhost`, and has no space; all else is a search. Without a scheme https is tried first, and http only
  when nothing answers there; a bad certificate never leads to http. `javascript:` and `data:` typed or pasted are searches.
- **Search:** DuckDuckGo by default; Google, Bing or an address with `%s` in the settings.
- **Other schemes** (`mailto:`, `tel:` and the rest) ask first, name the program's scheme and the site that asks, and need the
  user's click. The system never gets a path, `file:`, a scheme of one letter or raw text of a page.
- **Local files:** the user opens them (button, drop, command line, recent files, address bar). No web page does.
- **Downloads** go to the user's downloads folder, or are asked for by a setting; they are written to a `.part` file next to
  the target and renamed at the end, never over another file. A finished one opens only by the user's click, and one that
  Windows can run asks first. Each file gets the mark of the web (`Zone.Identifier`) with its address.
- **The profile** is `%LOCALAPPDATA%\Darkraise\Browser`: one JSON file a store (`settings`, `bookmarks`, `history`, `downloads`,
  `recent`), written to a temporary file and then renamed; a file that cannot be read is kept as `.bad` and the browser starts
  without it. Cookies with an expiry are one more file, encrypted for the user with `CryptProtectData`. The history holds
  10,000 entries and 90 days; "Clear browsing data" removes history, cookies and the cache. Nothing is sent anywhere.
- **Keys:** Ctrl+T, Ctrl+W, Ctrl+Shift+T, Ctrl+Tab, Ctrl+Shift+Tab, Ctrl+1 to 9, Ctrl+L, Alt+D, F6, Alt+Left, Alt+Right, F5,
  Ctrl+R, Ctrl+F5, Escape (stop), Ctrl+F, F3, Ctrl+D, Ctrl+H, Ctrl+J, Ctrl+O, Ctrl+plus, minus and 0, Alt+Home, F11. A page
  sees a key only when it is not one of these.
- **Names a page chooses** (titles, file names, addresses) are shown as text of one line without control or direction marks;
  a host with letters of other scripts is shown in its `xn--` form when it mixes them.
