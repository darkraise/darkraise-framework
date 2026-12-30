# Darkraise Browser: where the work stands

Plan: `docs/dforge/plans/2026-12-31-webview-browser.md`. Contracts and window states:
`docs/dforge/specs/2026-12-31-webview-browser-contracts.md`. Branch `feat/webview-browser`.

- 2026-12-31: phase 0 done: contract types with tests, the spec, and `tools/web-check.sh`, the quick check of the web folders
  (17 s with a filter, 66 s whole).
- 2026-12-31: phase 1 runs as two workflows in temporary checkouts, one branch each: `feat/webview-browser-net` and
  `-cookies` (network), `-page` and `-forms` (page). `git worktree list` names the checkouts. Next: merge net and page into
  `feat/webview-browser`, join the page with the real network in one test over a local server, run every web test, the
  control's tests and a strict build of core, then remove the checkouts and branches.
- Then phase 2: the window, `samples/Darkraise.Browser`. At hand in Win32UI: `TabControl`, `ToolBar`, `ProgressBar`,
  `EmptyState`, `IDropTarget`, `DropdownMenu`; `SettingsStore` in core; the issue panel in
  `samples/Shared/WebViewer/WebViewerView.cs`, to be split from the viewer.

Limits here: heavy jobs one at a time, 3 GB and 6 processors together. The disk had 9.5 GB free on 2026-12-31: remove
finished checkouts. A strict build of the whole core needs more than 3 GB: run it alone with up to 6 GB.

## Open security findings of the network code (automated reviews, 2026-12-31)

To fix with a failing test each when `feat/webview-browser-net` is merged, unless its own review has done so:

1. A host below a nested private suffix may name the domain above it: `x.s3.amazonaws.com` sets `Domain=amazonaws.com`.
   The cookie's domain and the host must have the same registrable domain (`WebSite.OwnerOf`), as in Chrome.
2. A cookie without a name whose value holds `=` is sent as if it had one (`=id=1` goes out as `id=1`), which passes the
   protection of `Secure` cookies and prefixes by name. Refuse it in `Write` and in the import, as Chrome does.
3. For phase 3: `GetScriptCookies` and `SetScriptCookie` take every page as its own top page. There are no frames yet, so
   nothing reaches it. Before `iframe` is built, both take the `NetworkInitiator`, and a frame of another site gets and
   sets `SameSite=None` cookies alone. The cache's partition then also tells whether the page that asks is of the top
   page's site: else a frame of another site finds an answer that the top page got with its `Lax` or `Strict` cookies.
4. Done by the wiring lane (cookies are part of `PartitionOf`); check its test at the merge. `AnswerCache`: an answer that was asked for with cookies is found by a request without them. Within one top page's
   partition, a script's `fetch` without credentials could then read what an image request brought with the user's
   cookies. `NetworkRequest.UsesCookies` becomes part of the match, in `Match` and `Store`, before `fetch` is built.
5. `AnswerCache`, accepted as it is: pages from local files share the partition `null`, as Chrome's `file:` pages share
   one. A local page could tell by time what another one loaded. No page of a web server is ever in that partition.
6. Behind a system proxy alone (`HttpPageNetwork.Transport.cs`, `PageDialer.PlaceAsync`): an answer counts as local when
   this computer resolves the name to a local address, but the proxy resolves it anew. A server of the internet that
   answers the two lookups differently gets a page with `IsLocalNetwork`, which may then reach the local network. Through
   a proxy only a literal local address, a localhost name and a name without a dot count as local; the lookup only refuses.
7. Same place: `intranet.` with its closing dot passes as a name of the internet when it cannot be resolved. Take the dot
   off first. A lookup that ran out of time refuses a page that may not reach the local network. One that finds no such
   name goes on, because behind many proxies a computer resolves no outside name. What stays, for the README: a proxy that
   resolves names itself can be led to a local address, and only the proxy can prevent that.
20. `CookieJar`: a cookie without `SameSite` goes with a form of another site for two minutes after it was set, as in
    Chrome, for sign-ins that end with such a form. Setting it again starts the two minutes anew, also with the same
    value, so a site that sends its session cookie with every answer never leaves them. As in Chrome, they start anew
    only when the value changed.

## Open findings of the form code (`WebPage.Submissions.cs`)

8. A form's navigation has no `Initiator` yet, so it would count as the user's own: `SameSite` cookies sent and the local
   network open to it. The history lane joins it with the page's identity. Check at the merge that no navigation a page
   causes, by form, link, script or refresh, leaves without one, with a test over each.
9. A GET form that a script submits without the user's action is reported with its whole address, so what the user typed,
   a password too, stands in the report and in what "Copy report" copies. Report the form's action without its query.

## Open findings of page loading (`feat/webview-browser-page`)

10. **High, before the browser opens any site.** `PageText.cs`: a server's `charset=unicode-1-1-utf-7` makes .NET throw
    `NotSupportedException`, which nothing catches (shown on 2026-12-31 for all three aliases of UTF-7), so a web page can
    end the process. It also takes encodings that no browser reads: UTF-32, EBCDIC, HZ, ISO-2022-KR. `WebTextDecoder` of
    the network branch has the list of the Encoding standard: `PageText` reads through it and its own table goes.
11. `WebPage.Navigation.cs`: with a network, a script opens a `mailto:` or other foreign scheme without a click. Without
    the user's action only http, https and, from a local page, local files may be opened.
12. `WebDocumentReader.cs`: `nosniff` is ignored for an answer without a type (`&&` binds before `or`), so text a user
    uploaded to a site could be shown as HTML. With `nosniff` such an answer is text or a download, never markup.
13. `WebPage.Scripts.cs`: errors of a script from another origin reach the page whole. As in a browser, `onerror` and
    `unhandledrejection` then say "Script error." without file, line and error; the report keeps the details.
    Seems done on the branch (3b06452fa5); check at the merge.

`<a download>` to a web address (46a7c2e4fe, `WebPage.Navigation.cs` and `WebDocumentReader.cs`):

14. Only the link's own address is held to the page's origin. After a redirect to another origin the link's file name goes
    on being used, so another site's answer is saved under a name this page chose. Then `download` no longer counts, and
    the answer is an ordinary page or download.
15. `Navigate` reads `download` from the element again, after the script has ended, while the address was taken before: a
    script can change the link in between. The name, the address and the referrer rule are read once, into `Departure`.
16. A script's `click()` on such a link needs no action of the user and does not use up `_downloadSpent`, as a `blob:`
    link's download does: a page could ask to save file after file. The same gate for both, one file for each action.

## Open findings of `WebView` (7c2051ee1e, `src/Darkraise.Win32UI/Controls/Web`)

17. `WebViewHost.ConfirmResend`: a held Enter answers "Send it again?" with yes. As `SaveFile` does, wait until the keys
    are up and answer no when they stay down. No is the default button, and the question names the server.
18. `Reload` after a setting such as `Network` or `RunsScripts` changed loads the address as the user's own: a page that
    another one opened loses its `Initiator` and `Referrer`, and with them the bars of the local network and `SameSite`.
    The entry's own navigation is used again.
19. `Go` shows an entry with the page's old settings: scripts turned off since still run after "Back". When
    `IsPageCurrent` is false, `Go` makes the page anew and loads the entry's navigation, as `Reload` does.
