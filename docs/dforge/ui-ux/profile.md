# UI profile

**Platform:** windows
**Harness:** `tools/capture.sh --mode dark,light --size <w>x<h> [--state <s>] "<Page>"` renders demo pages of `samples/Darkraise.Win32UIDemo` to PNG without showing a window; `tools/app.sh demo start|stop` runs the demo live, and `tools/drive.ps1` opens its pages, themes and capture states
**UI test runner:** `tools/test.sh --project win32ui "<filter text>"` (xUnit; controls are driven through their `*ForTest` seams, never through a window)
**UI paths:** `src/Darkraise.Win32UI/Controls/*.cs` `src/Darkraise.Win32UI/Builder/*.cs` `src/Darkraise.Win32UI/Theming/*.cs` `samples/Darkraise.Win32UIDemo/Demos/*.cs`
**Design system:** Darkraise.Win32UI: `ThemeTokens` (`src/Darkraise.Win32UI/Theming`), the rules of `docs/win32ui/design-system.md` and the per-family recipes of `docs/win32ui/design/*.md`
**Viewports:** 1280x800, 800x600 (100% scale)
**Themes:** dark, light (default preset)
**Users:** the owner as a game developer browsing and inspecting assets with mouse and keyboard; developers of other apps on the framework (darkraise-modder, darkfoto) as users of the controls
**Voice:** plain, sentence case, verbs on buttons
**Screenshots:** local

## Decisions

- 2026-12-09 — State boards are captures of the real control: a control's demo page implements `ICaptureStates`, and its
  captures in dark and light are the boards the owner looks at. No mockup is drawn first. (Owner: "Real captures".)
- 2026-12-09 — Proofs are captured at 1280x800 and 800x600. (Owner: "1280x800 and 800x600".)
- 2026-12-09 — Asset-viewer programme: the proof's judge round is deferred to M8 with the other review rounds; each UI
  epic still writes its proof report and captures, and ends on `UI proof: pending`. (Owner: "Defer to M8".)
- 2026-12-09 — `ThumbnailGrid` list view keeps one compact row height; the thumbnail size setting changes the grid view
  only. (Owner: "Fixed small rows".)
- 2026-12-12 — Asset-viewer M8 fix round (all 16 proofs judged fix): keyboard behaviour and Tab order are proven by
  in-process tests driving the key handlers and focus order through the seams, with no visible run. (Owner: "In-process
  tests".)
- 2026-12-12 — Views cut at 800x600 are fixed to fit (word-boundary wrapping, tooltips where text truncates), not
  accepted. (Owner: "Fix to fit".)
- 2026-12-12 — Where the built UI differs from a proof's written contract (labels, copy, sizes, tokens, a promised
  scene script), the UI is changed to match the contract. (Owner: "Match the contract".)
- Win32UI has no UI Automation tree (`docs/win32ui/known-limitations.md` §1): accessibility is proven by keyboard walk,
  focus visibility and contrast, not by an automation scan.
- Hover, pressed and focus states are exercised live or through seams; a capture shows them only where a page's
  capture state forces them.
