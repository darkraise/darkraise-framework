# Darkraise Browser: hand test on Windows

For the owner, about 40 minutes. It covers what no test here can see: a real window, a real keyboard, real sites. For each line
write "ok" or what you saw; a picture helps. In a page that looks wrong, open the menu of the "could not show" panel and take
"Copy report".

Build and start, from Git Bash in this checkout:

```text
dotnet publish samples/Darkraise.Browser -c Release -r win-x64 -o artifacts/browser
artifacts/browser/darkraise-browser.exe
```

Use no site with a password that matters to you: this is a first try.

## 1. Window

- [ ] It starts in under about two seconds; the start page is readable in dark and in light (Settings).
- [ ] Drag the window by the empty part of the tab bar, snap it left and right, maximize it, move it to a screen with another scale.
- [ ] Open 10 tabs, close some with Ctrl+W and the middle button, bring one back with Ctrl+Shift+T.
- [ ] F11 and back. Ctrl+Plus, Ctrl+Minus, Ctrl+0. Ctrl+F finds a word and F3 goes on.
- [ ] Close the browser with three tabs open and start it again: they come back if the setting says so.

## 2. Typing

- [ ] Japanese, Chinese and Korean input in the address bar, in a search field of a page and in a large text field: the text being
      composed shows at the caret, the list of candidates stands beside it, Enter takes the word and does not send the form.
- [ ] Vietnamese (Telex or VNI): `tiếng Việt` comes out right.
- [ ] Select, copy, cut and paste with keys and with the right mouse button, in a page and in a field.

## 3. Dialogs and downloads

- [ ] A page's `alert`, `confirm` and `prompt` name the site. Address: open `tests/assets/verification/webview/pages` by file, or any
      site that asks.
- [ ] A click on `mailto:` asks before another program opens.
- [ ] Download a PDF and a ZIP of over 50 MB: progress, pause of the network (switch Wi-Fi off), cancel, "Show in folder".
- [ ] Right-click the file, Properties: Windows says that it came from another computer.
- [ ] Drop an HTML file on the window; open one with Ctrl+O.
- [ ] `https://expired.badssl.com/` is refused, with no way around it. Your router's address asks or says why not.

- [ ] `https://revoked.badssl.com/` is refused as revoked at the second try at the latest: the first may come before
      the list is there. With "Check for revoked certificates" off in the settings, and after a restart, it loads.
- [ ] Open `https://github.com`, close the browser, start it again and type `http://github.com`: it goes to https.

## 4. Ten sites

For each: does it show, scroll smoothly, react to clicks within a moment, and does the rest of the window keep working?

- [ ] Wikipedia: an article; search; a picture.
- [ ] MDN: the page of `Array.prototype.map`; the menu at the left.
- [ ] BBC News and VnExpress: the front page and two articles.
- [ ] GitHub: a repository, a file, an issue.
- [ ] Stack Overflow: a question, found by search.
- [ ] Hacker News: a story and its comments.
- [ ] react.dev: the first page of "Learn"; its own fonts and colours of code.
- [ ] The Verge: known to be heavy; write how long it takes.
- [ ] DuckDuckGo: search for something and open a result.
- [ ] One that you use every day.

Letters deserve a look of their own: text in a page's own font is drawn by us and not by Windows. Compare BBC News and react.dev with
Chrome beside it, at 100 % and at 150 %: too thin, too heavy, blurred or uneven?

## 5. At the end

- [ ] Task Manager: memory with five sites open, and a minute after four of them are closed.
- [ ] "Clear browsing data", then a look at the history and at a site that knew you.
- [ ] Nothing of `darkraise-browser.exe` is left running after the window is closed.
