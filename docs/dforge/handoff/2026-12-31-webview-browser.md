# Darkraise Browser: where the work stands

Plan: `docs/dforge/plans/2026-12-31-webview-browser.md`. Contracts and window states:
`docs/dforge/specs/2026-12-31-webview-browser-contracts.md`. Branch `feat/webview-browser`.

- 2026-12-31: phase 0 done: contract types with tests, the spec, and `tools/web-check.sh`, the quick check of the web folders
  (17 s with a filter, 66 s whole).
- 2026-12-31: phase 1 done: network, page loading, history, forms, downloads and the members of `WebView`, joined
  (`WebPageOverNetworkTests` loads whole pages from local servers) and reviewed. The findings 1 to 29 of the automated reviews
  are fixed with tests, but for 3 and 5 below. 7,536 web tests pass; the HTML, book and document tests too.
- Phase 2 runs as a workflow in `feat/webview-browser-window` and `-model` (`git worktree list`), by the design in the spec:
  the window, `samples/Darkraise.Browser`. At hand in Win32UI: `TabControl`, `ToolBar`, `ProgressBar`,
  `EmptyState`, `IDropTarget`, `DropdownMenu`; `SettingsStore` in core; the issue panel in
  `samples/Shared/WebViewer/WebViewerView.cs`, to be split from the viewer.

Limits here: heavy jobs one at a time, 3 GB and 6 processors together. The disk had 9.5 GB free on 2026-12-31: remove
finished checkouts. A strict build of the whole core needs more than 3 GB: run it alone with up to 6 GB.

A build of the whole core fits into 3 GB with `DOTNET_GCConserveMemory=7 DOTNET_gcConcurrent=0
DOTNET_GCHeapHardLimitPercent=0x55` and `-p:RunAnalyzers=false`; with the analyzers it does not. The quick check runs them
over Web, Layout and Scripting, CI over the rest. Fonts of the book tests and `djvu.zip` are LFS files, fetched here.

## Open

3. Before `iframe` (phase 3): `GetScriptCookies` and `SetScriptCookie` take every page as its own top page. Both take the
   `NetworkInitiator` then, and a frame of another site gets and sets `SameSite=None` cookies alone. The cache's partition
   then also tells whether the page that asks is of the top page's site.
5. Accepted: pages from local files share the cache partition `null`. No page of a web server is ever in it.
- Before `fetch` (phase 3): `NetworkRequest` has no redirect mode, no-cors against cors, referrer policy or CORS check of the
  answers of redirects, and `Access-Control-Request-*` headers of a page are dropped.
- A body that keeps sending a few bytes within each idle limit has no limit on its whole time.
- `WebPage.GoAsync` to an entry that is not kept any more loses the page shown (`WebHistoryEntry.CanLoad` tells).
- `PaintDeepNestingTests` overflowed its 512 KiB stack once under load, which ends the whole test program.
- Never run so far: Windows (175 `WebView` tests need it), NativeAOT, the message boxes, a strict build of all of core and
  of the control.

For the owner: may an address of the internet that the user opened lead the browser on, by a redirect, into the local
network? Now it may, as in browsers without private network access. The other way is to stop with "Open anyway".

## Open findings of the browser's model (`feat/webview-browser-model`, automated reviews)

30. `DisplayText`: a host whose label is of one other script alone is shown in its letters, so Cyrillic look-alikes of a Latin
    name (`xn--80ak6aa92e.com`, which reads "apple") pass. As Chrome does: such a label made only of letters that look Latin
    stays `xn--`, unless the top-level domain is of that script.
31. `DisplayText`: signs without a script pass in a host, such as U+2044 and U+2215, which look like `/` and end the host for
    the eye. A shown label holds letters, marks, digits and the hyphen alone; U+01C3 (looks like `!`) and its like do not pass.
32. `BrowserWindowModel`: "Reopen closed tab" keeps the address alone and loads it as the user's own. A tab that a page opened
    to a local address, and that was refused, then loads. The closed tab keeps who led there, and is loaded in that name;
    the session file of the last time likewise.
    Half done by `BrowserTab.AddressToKeep`, which leaves out a tab that was refused: one that a page opened and that is
    closed, saved or duplicated while it still loads keeps the address. Until it has loaded, such a tab keeps only the page
    it shows, or who led there goes along.
33. `WebPage.ContextMenu.cs` (`feat/webview-browser-window`): the menu of a link names and copies the address of the moment it
    was opened, and "open in a new tab" reads the link anew, which a script may have changed meanwhile. The address, the
    referrer rule and the initiator are taken once, when the menu opens, and are what every item of it uses.
34. `FileNames`: a file whose extension is a class id, such as `a.txt.{3050F4D8-98B5-11CF-BB82-00AA00BDCE0B}` (an HTA), is run by
    Windows and shown without that extension, and `IsProgram` says no. `Safe` takes the braces of such an ending away, and
    `IsProgram` says yes to any extension in braces.
35. `KeptText.WebAddress`: `https:///me:pw@a.example/` and `https://\me:pw@a.example/` keep the name and password, which then
    stand in the history file, because the parser skips every slash there. The kept address is written from the parsed
    `WebAddress` without them.
36. `BrowserProfile.ClearAsync` for downloads and `ClearZooms` for the history leave the `.bad` and `.tmp` copies of
    `downloads.json` and `settings.json`, which name files and sites. They are deleted too, also when the list is empty.
37. `ErrorText`: a host of more than 80 characters is cut at its end, where the site's own name stands, so
    `bank.example.<long>.evil.test` reads as the bank. It is cut at the front, at a dot. The same for every place that
    shortens a host (tab, address bar, questions).
42. `Downloads.StopAsync`: when a write does not end in time, the entry is kept with the path that was meant, not that of the
    `.part` file in use, if closing overtook the posted `Begin`. The next start then deletes a `.part` file by that name, which
    may be another program's. The path is taken from `run.Part` wherever `Running` is kept.

## Open findings of the browser's window (`feat/webview-browser-window`, d9fee648e2, `Views/TabPage.cs`)

38. **High.** "Allow for this site" allows `Tab.Address`, which is the address asked for while another page loads: a page can
    have the user allow the local network for a site that is not the one shown. The button is bound to the origin of the
    page whose part was refused, names it, and does nothing once another page is shown.
39. Reload with Ctrl+F5, and a reload of a tab without a view, load the address as the user's own (as finding 18 did): who led
    there and the referrer are lost, and with them the bars of the local network and `SameSite`. The entry's own navigation
    is used with `Reload`. A tab refused for the local network goes on by "Open anyway" alone. Duplicate likewise.
40. A question of a page stays after Back, Forward and Reload, so its answer counts for a page that is gone. Every way to
    another document refuses the open questions, and `Answer` takes the question that was shown.
41. A question is answered at once, so a page that knows when the user will click or press Enter gets a yes. Yes counts only
    after the question was shown unchanged for half a second and the keys are up, and a page has one question waiting.
43. `ClickGuard`: it looks now and then whether a key or button is down, so a user who clicks quickly over and over is taken
    for one who lets go. Each press that the window hears starts the half second anew, also one that the guard refused.
44. "Allow for this site" (38) has no such guard, though a page can make its row appear or move under the pointer.
45. `TabPage.IsSeen`: a page under the start page counts as seen again as soon as anything loads in the tab, so its script's
    message box shows over a load the user began. A covered page stays unseen until the user goes back to it.
