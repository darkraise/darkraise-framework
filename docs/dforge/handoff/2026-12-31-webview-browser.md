# Darkraise Browser: where the work stands

Plan: `docs/dforge/plans/2026-12-31-webview-browser.md`. Contracts and window states:
`docs/dforge/specs/2026-12-31-webview-browser-contracts.md`. Branch `feat/webview-browser`.

- 2026-12-31: phase 0 done: contract types with tests, the spec, and `tools/web-check.sh`, the quick check of the web folders
  (17 s with a filter, 66 s whole).
- 2026-12-31: phase 1: network and page loading are merged and joined (`WebPageOverNetworkTests` loads whole pages from
  local servers through both). The findings 8 to 25 below are being fixed on `feat/webview-browser-leave` and `-keep`, which
  one review then merges into `-leave`. Next: merge `-leave`, take the closed findings out of this file, run every web test,
  the control's tests, the encoding tests and a strict build of core, remove the checkouts and branches.
- Then phase 2: the window, `samples/Darkraise.Browser`. At hand in Win32UI: `TabControl`, `ToolBar`, `ProgressBar`,
  `EmptyState`, `IDropTarget`, `DropdownMenu`; `SettingsStore` in core; the issue panel in
  `samples/Shared/WebViewer/WebViewerView.cs`, to be split from the viewer.

Limits here: heavy jobs one at a time, 3 GB and 6 processors together. The disk had 9.5 GB free on 2026-12-31: remove
finished checkouts. A strict build of the whole core needs more than 3 GB: run it alone with up to 6 GB.

## Open security findings of the network code (automated reviews, 2026-12-31)

3. For phase 3: `GetScriptCookies` and `SetScriptCookie` take every page as its own top page. There are no frames yet, so
   nothing reaches it. Before `iframe` is built, both take the `NetworkInitiator`, and a frame of another site gets and
   sets `SameSite=None` cookies alone. The cache's partition then also tells whether the page that asks is of the top
   page's site: else a frame of another site finds an answer that the top page got with its `Lax` or `Strict` cookies.
5. `AnswerCache`, accepted as it is: pages from local files share the partition `null`, as Chrome's `file:` pages share
   one. A local page could tell by time what another one loaded. No page of a web server is ever in that partition.
Items 1, 2, 4, 6, 7 and 20 are fixed. The network branch is merged (42fc4a25ae) and its checkout is gone.

For the owner: may an address of the internet that the user opened lead the browser on, by a redirect, into the local
network? Now it may, as in browsers without private network access. The other way is to stop with "Open anyway".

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

## Open findings of links and forms that lead to files (df08fcef13)

21. **High, before the window opens anything by the system.** `WebPage.Navigation.cs`: with `<base href="foo:bar">` a
    link such as `\\server\share\a.exe` or `a.exe` is no address, the check for files is skipped, and the raw text goes to
    the host, which may give it to the system's shell. For a web page what cannot be parsed is refused and reported, the
    raw text never leaves, and `FindBase` takes no base that nothing can be relative to. Tests: that base with a UNC path,
    a bare file name and `C:\a.exe`.
22. `FormSubmission.cs`: an action such as `C:/a.exe` counts as a file for a web page only. From a page of `LoadHtml` or a
    local file it leaves as an address of the scheme `c`, without a `Navigation`. A scheme of one letter is a file for
    every page, and what `ToFile` cannot resolve is refused. The host half, for phase 2: the window hands the system
    only schemes it names, after asking, and never a path.

## Open findings of the kept form fields (7b768d4c5b, `WebPage.KeptFields.cs`)

23. **High.** Fields go back into whatever document the entry's address gives now. When it redirects to another origin
    since, that site's scripts read what the user typed on the first one. The origin (for a local page, the file) is kept
    with the fields; for another one, or an opaque one, they are dropped.
24. The "show password" button of many pages makes the field `type=text`; left so, the password is kept. A field that was
    of type password once is never kept, whatever it is now; the mark goes along when the field's state is copied.
25. `WebDocumentReader.cs`, `IsUnkept`: only the first `Cache-Control` header is read, so `no-store` in a second one is
    missed. Every header of that name counts, by its directives, as `AnswerCache` reads them.

## Open finding of the history (785378eb18, `WebPage.History.cs`), not in the running fixes

26. **High, before the browser opens any site.** Entries of one document (`pushState`) share a `HistoryDocument`, and going
    between them loads nothing. When one of them is loaded again and its server now redirects to another origin, the others
    still count as this document's: the next step back or forward shows the other site's page under the first site's address
    and origin. Fix after `-leave` is merged, beside 23: a load of an entry that ends in another origin gives the entry a
    `HistoryDocument` of its own, without state, fields and scroll, and `GoAsync`, `IsOwn` and `ShowEntry` also ask for the
    same origin. Test: two entries, away, back to the first, which redirects, then forward.

27. On `-leave`: a script's `history.back()` loads the entry with the calling page as `Initiator` in place of the entry's own.
    An entry that another site opened, such as a form posted to a bank, then counts as the bank's own request once a page
    of the bank steps back to it, and gets the `SameSite` cookies it was refused the first time. The farther of the two
    decides: the entry's own initiator stays when it is of another site than the entry's address, else the caller's.
28. On `-leave`, `PageDestination.cs`: the address of another program keeps quotes and spaces (`foo:a" --run x`), as the URL
    standard writes it, and Windows puts it into that program's command line. Chrome escapes it before it leaves; so does
    `PageDestination` for the kind `Program`, with and without a network, and for the `mailto:` of a form: quote, space,
    backtick, `<`, `>`, `\`, `^`, `|` and control characters as percent codes, everywhere in the address.
29. On `-leave`, `WebPage.Navigation.cs`: a user's own click on a link to another program does not use up the action, so a
    script may open a second one after it. `Leave` spends it for every new window and every program, whoever asked.
