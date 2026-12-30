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
