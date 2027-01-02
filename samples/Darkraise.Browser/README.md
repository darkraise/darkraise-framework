# Darkraise Browser

A small web browser for Windows on this repository's own engine (`src/Darkraise/Web`) and controls (`src/Darkraise.Win32UI`).
It publishes with NativeAOT as one program, `darkraise-browser.exe`.

```text
darkraise-browser                              the start page
darkraise-browser example.org page.html        each address or file in a tab
```

What is given there, dropped on the window or picked opens or is refused; it is never searched for. A second start hands its
addresses to the window that is open.

A build that is not published has one more: `darkraise-browser --capture-states FOLDER` takes a picture of each state of the
window, with made-up data and no network, for `tools/capture.sh --browser`. `dotnet publish` leaves it out
(`-p:HasCapture=true` puts it in).

## Folders

- `Model/` decides: tabs, addresses, history, bookmarks, downloads, settings, error pages. It knows no window, so it is tested on
  every system.
- `Views/` shows: `BrowserView` is the window, `TabPage` one tab with its `WebView`, `BrowserSession` what the tabs share.
- `Platform/` calls Windows: the shell, the file dialogs, the profile folder, `CryptProtectData`, the mark of the web.
- `Capture/` holds the made-up browser of `--capture-states`, which the published program does not have.

## Keys

| Keys | What they do |
| --- | --- |
| Ctrl+T, Ctrl+W, Ctrl+Shift+T | New tab, close it, open the last closed one again |
| Ctrl+Tab, Ctrl+Shift+Tab, Ctrl+1 to Ctrl+8, Ctrl+9 | Next tab, previous tab, a tab by its place, the last tab |
| Ctrl+L, Alt+D, F6 | The address bar |
| Alt+Left, Alt+Right, Alt+Home | Back, forward, the start page |
| Ctrl+R or F5, Ctrl+F5, Escape | Reload, reload without the cache, stop |
| Ctrl+F, F3, Shift+F3 | Find in the page, next match, previous match |
| Ctrl+Plus, Ctrl+Minus, Ctrl+0 | Zoom of the site |
| Ctrl+D, Ctrl+H, Ctrl+J, Ctrl+O | Bookmark, history, downloads, open a file |
| F11 | Full screen; the address bar comes while you are in it |

An open menu, bookmark editor or dialog has the keys first. Hold the Back or Forward button, right-click it or press the Menu key
on it for the list of pages.

## What it keeps

Everything is in `%LOCALAPPDATA%\Darkraise\Browser`, on this computer alone: settings with the zoom of sites, bookmarks, 90 days of
history, the lists of downloads and recent files, the open tabs, and, encrypted for the user, the cookies that sites want kept,
what they store with scripts (`localStorage`) and which of them want https alone (`https.bin`). Several browsers may share it: a
cookie or a site that ends in one of them stays where another has renewed it.

- A page is shown before all its files are there. Until they are, the tab and the progress line show that it loads and Stop ends
  the rest; the page can be used, and reloaded with the keys. Its icon is read at the end.
- The tabs from last time open again when the setting says so, and each loads once it is shown. After a crash the browser asks
  first, and asks again at the next start until you answer. Ctrl+Shift+T brings them back in any case.
- A page that goes on to another one by itself has one place in the history, that of the last one.
- "Clear browsing data" removes the history, recent files, zoom, closed tabs, cookies and what sites stored, which of them want https alone,
  stored page files and the sites allowed on the local network, and says so when the disk did not let it. A setting does that each time the browser
  closes, together with the list of downloads.
- What a site stores is in a file for each site and origin, `storage-….bin`, 20 MiB for each site and 50 MiB
  together; the site that has the most gives room, by its file written longest ago. It is written about a second after a change, and at most once in a minute when it is large.
  `sessionStorage` is the tab's and is never written.
- Pictures and fonts of more than 1 MiB are in the folder `Pages` while a page uses them, up to 1 GiB for each tab, and go with it. What
  is left there after the computer broke off is deleted at the next start.
- Bookmarks go to and come from the HTML file that other browsers write (the menu of the bookmarks page).

## What a page may do

- Titles, addresses, file names and messages of a page are shown as one plain line without control or direction characters.
- An address of another program (`mailto:`) opens it only after a question that names the scheme and the site.
- Its messages name its site, and only a page that you see shows any. What is below the start page or in another tab asks nothing.
- A click agrees to a question, or to "Open anyway", once it has stood there for half a second with no key or button held.
- A file that a page wants to save by itself is asked about; one that you clicked is saved to the downloads folder and marked
  as coming from the web, also when the page made it itself. No file opens by itself, and all but pictures, texts and other
  plain documents ask first.
- A page of the web reaches no server of the local network until you allow it for that site, and never a file of this computer.
  An address of the internet that sends the browser on to there stops too, until you choose "Open anyway".
  Files on other computers (`\\server\share`) are not opened at all.
- A site whose certificate is not trusted is not opened, and there is no way around it.
- A site whose certificate its authority has revoked is not opened either, when the public list that says so can be read within
  two seconds. A setting turns that off. The lists are asked for again after each start of the browser.
- An address typed without `http://` or `https://` is asked over https, and over http only when nothing answers there. A site that
  has asked for https alone (`Strict-Transport-Security`) is never asked over http, also after a restart.

- A frame of another site cannot read the page around it, shows no message, and leads the tab elsewhere, opens a tab or saves a
  file only after you clicked or pressed a key in it. It gets only those of its cookies that its server marked for that
  (`SameSite=None`), and stores apart from what it stores as a page of its own.

## What sites need

There is: HTML, CSS, scripts and modules, `fetch` and `XMLHttpRequest` with the rules for other origins, frames with messages between
them, cookies, `localStorage`, `history` and forms, and code that scripts make from text where the site allows it (`eval`, templates
that a library compiles in the page). `src/Darkraise/Web/README.md` has the whole list, and under "Left out" what a
script finds undefined. Sites miss most:

- `WebSocket`, `EventSource`, workers and notifications: a chat or a live list asks again with `fetch`, or shows nothing new.
- `contentEditable`, and drawing on a `canvas`.
- What a page keeps in `indexedDB` is there until the page is left.
- Files picked in a form.
- A frame of the page's own origin is as far from it as one of another site: `contentDocument` is null, but for the blank frames that
  the page made itself.
- The font a page brings, while a text field in it is being typed in: the field's text shows in a font of the system until the field
  is left.

## Limits

It does not print, play video or sound, or sync.
