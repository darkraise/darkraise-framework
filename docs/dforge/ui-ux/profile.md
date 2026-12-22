# UI profile

**Platform:** Windows desktop: Darkraise.Win32UI (Win32, Direct2D, NativeAOT); the embeddable image editor `Darkraise.Imaging.Editor` runs inside it
**Harness:** `tools/capture.sh` (Windows only): headless PNGs of Win32UI Demo pages (`samples/Darkraise.Win32UIDemo`) through its CaptureHarness, without showing a window (`tools/capture.sh --mode dark,light --size <w>x<h> [--state <s>] "<Page>"`); editor dialogs are states of the page "Image Editor: Surfaces" (`tools/capture.sh --mode dark,light --state dialog-<Name> "Image Editor: Surfaces"`); `tools/app.sh demo start|stop` runs the demo live, and `tools/drive.ps1` opens its pages, themes and capture states
**UI test runner:** `tools/test.sh --project editor` and `--project win32ui` (Windows only; on the Linux dev host through the `ci.yml` dispatch input `windows=true`); `tools/test.sh --project win32ui "<filter text>"` narrows a run (xUnit; controls are driven through their `*ForTest` seams, never through a window)
**UI paths:** `src/Darkraise.Imaging.Editor/*` `src/Darkraise.Win32UI/Controls/*` `src/Darkraise.Win32UI/Theming/*` `src/Darkraise.Win32UI/Builder/*` `samples/Darkraise.Win32UIDemo/*` `*.drui`
**Design system:** Darkraise.Win32UI controls and `ThemeTokens` (`src/Darkraise.Win32UI/Theming`; presets default, glass, flat; densities compact, comfortable, spacious), the rules of `docs/win32ui/design-system.md` and the per-family recipes of `docs/win32ui/design/*.md`
**Viewports:** desktop windows and dialogs at their default size; no responsive breakpoints; asset-viewer proofs at 1280x800 and 800x600 (100% scale)
**Themes:** dark, light (default preset)
**Users:** darkfoto photographers editing and exporting photos on Windows with mouse and keyboard, often sharing exports on the web; the owner as a game developer browsing and inspecting assets with mouse and keyboard; developers of other apps on the framework (darkraise-modder, darkfoto) as users of the controls
**Voice:** plain, sentence case, verbs on buttons (existing labels: "Preserve metadata", "Strip all metadata")
**Screenshots:** local

## Decisions

- 2026-12-10 — The Linux dev host cannot render Win32UI: behaviour is proven by view-model tests in the editor suite on the `windows=true` dispatch, and rendering rows stay `unverifiable` until the owner accepts them after a Windows capture (owner, Image metadata epic).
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
- 2026-12-13 — The December review of Win32UI supplies a working matrix for its own proofs: windows of 960x640, 1200x800 and 1600x1000 logical pixels (the fixed scenes need 960x640); 100%, 125%, 150% and 200% scaling for field and label geometry; Default and Flat, each in Light and Dark, with saved System checked separately; all twelve built-in surface palettes for field contrast. Live interaction runs through `dotnet run --project samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`, and `bash tools/scenes.sh cards-50` runs alone, with default counts, on a dedicated interactive desktop: it uses a foreground window and moves the pointer. The matrix is a verification target. It makes no claim about products using custom palettes or about Windows contrast-theme support (owner, Win32UI December epic).
- 2026-12-13 — Retain the existing visual identity and startup defaults. Treat any new appearance as a separate decision (owner, Win32UI December epic).
