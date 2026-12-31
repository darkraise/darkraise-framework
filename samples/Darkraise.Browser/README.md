# Darkraise Browser

A small web browser for Windows on this repository's own engine (`src/Darkraise/Web`) and controls (`src/Darkraise.Win32UI`).
It publishes with NativeAOT as one program, `darkraise-browser.exe`.

```text
darkraise-browser                              the start page
darkraise-browser example.org page.html        each address or file in a tab
darkraise-browser --capture-states FOLDER      a picture of each state of the window, with made-up data and no network
```

A second start hands its addresses to the window that is open.

## Folders

- `Model/` decides: tabs, addresses, history, bookmarks, downloads, settings, error pages. It knows no window, so it is tested on
  every system.
- `Views/` shows: `BrowserView` is the window, `TabPage` one tab with its `WebView`, `BrowserSession` what the tabs share.
- `Platform/` calls Windows: the shell, the file dialogs, the profile folder, `CryptProtectData`, the mark of the web.
- `Capture/` holds the made-up browser of `--capture-states`.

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
| F11 | Full screen |

## What it keeps

Everything is in `%LOCALAPPDATA%\Darkraise\Browser`, on this computer alone: settings with the zoom of sites, bookmarks, 90 days of
history, the lists of downloads and recent files, the open tabs, and the cookies that sites want kept, encrypted for the user.

- The tabs of the last time open again when the setting says so, and each loads once it is shown. After a crash the browser asks
  first. Ctrl+Shift+T brings them back in any case.
- "Clear browsing data" removes the history, recent files, zoom, closed tabs, cookies and kept files of pages. A setting does
  that each time the browser closes, together with the list of downloads.
- Bookmarks go to and come from the HTML file that other browsers write (the menu of the bookmarks page).

## What a page may do

- Titles, addresses, file names and messages of a page are shown as one plain line without control or direction characters.
- An address of another program (`mailto:`) opens it only after a question that names the scheme and the site.
- A file that a page wants to save by itself is asked about; one that you clicked is saved to the downloads folder and marked
  as coming from the web. No file opens by itself.
- A page of the web reaches no server of the local network until you allow it for that site, and never a file of this computer.
- A site whose certificate is not trusted is not opened, and there is no way around it.

## Limits

It does not print, play video or sound, or sync.
