# darkraise-webview

A window showing one local HTML page through the `WebView` control, reloading when the page or a file it loaded
changes (UI contract of `docs/dforge/plans/2026-12-17-webview.md`, view "Web viewer"). Its view,
`samples/Shared/WebViewer/WebViewerView.cs`, is also the Win32UI Demo's "Web viewer" page.

```
darkraise-webview [--no-scripts] PAGE.html
darkraise-webview [--no-scripts] --capture OUT.png [--size WxH] [--color-scheme light|dark] [--font-override FONT.ttf] [--scenario FILE.json] PAGE.html
```

No page, an empty path, or more than one, prints the usage on stderr and exits 2.

- The page's scripts run; `--no-scripts` leaves them out. `localStorage` lasts as long as the viewer.
- The strip below the page counts the issues the page could not show and its scripts' errors, also those that come later;
  "Show" lists them, "Copy issues" copies them as `kind<TAB>message<TAB>location<TAB>count` lines. F5 reloads, Alt+Left returns to the previous page, Escape closes the
  panel when the focus is in it or in the strip.
- A clicked web address opens in the default browser, a local `.html` file in the same window; any other target is
  listed as an issue.
- `--capture` shows the page alone (no strip) with a client area of `--size` (default 1280x800, at 100 % display
  scale), runs the scenario's steps (`{"steps": [...]}`: `hover`, `click`, `key`, `type`, `range`, `scroll` and
  `advance`, as `tools/webview/reference.mjs` runs them in Chrome), waits until the page has loaded and decoded its images, writes the
  client area as a PNG and exits 0, or 1 with the reason on stderr. `--font-override` lays the page out with a font file
  and sets every element's `font-family` to the file's name, as the references force the box font; drawing finds that
  family through DirectWrite, so it has to be installed.

The `ci.yml` dispatch `webview=true` publishes it with NativeAOT on `windows-latest`, installs `WebBox.ttf`, captures
every variant of the corpus and blind pages with it and with Chrome, and compares them with
`tools/webview/pixel_compare.py` (step `WebView pixel comparison`); the system-font captures are uploaded unchecked.
