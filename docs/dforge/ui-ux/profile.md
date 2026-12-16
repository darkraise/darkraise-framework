# UI profile

**Platform:** Windows desktop: Darkraise.Win32UI (Win32, Direct2D, NativeAOT); the embeddable image editor `Darkraise.Imaging.Editor` runs inside it
**Harness:** `tools/capture.sh` (Windows only): headless PNGs of Win32UI Demo pages through its CaptureHarness; editor dialogs are states of the page "Image Editor: Surfaces" (`tools/capture.sh --mode dark,light --state dialog-<Name> "Image Editor: Surfaces"`)
**UI test runner:** `tools/test.sh --project editor` and `--project win32ui` (Windows only; on the Linux dev host through the `ci.yml` dispatch input `windows=true`)
**UI paths:** `src/Darkraise.Imaging.Editor/*` `src/Darkraise.Win32UI/Controls/*` `src/Darkraise.Win32UI/Theming/*` `src/Darkraise.Win32UI/Builder/*` `samples/Darkraise.Win32UIDemo/*` `*.drui`
**Design system:** Darkraise.Win32UI controls and `ThemeTokens` (presets default, glass, flat; densities compact, comfortable, spacious)
**Viewports:** desktop windows and dialogs at their default size; no responsive breakpoints
**Themes:** dark, light
**Users:** darkfoto photographers editing and exporting photos on Windows with mouse and keyboard, often sharing exports on the web
**Voice:** plain, sentence case, verbs on buttons (existing labels: "Preserve metadata", "Strip all metadata")
**Screenshots:** local

## Decisions

- 2026-12-10 — The Linux dev host cannot render Win32UI: behaviour is proven by view-model tests in the editor suite on the `windows=true` dispatch, and rendering rows stay `unverifiable` until the owner accepts them after a Windows capture (owner, Image metadata epic).
- 2026-12-13 — The December review of Win32UI supplies a working matrix for its own proofs: windows of 960x640, 1200x800 and 1600x1000 logical pixels (the fixed scenes need 960x640); 100%, 125%, 150% and 200% scaling for field and label geometry; Default and Flat, each in Light and Dark, with saved System checked separately; all twelve built-in surface palettes for field contrast. Live interaction runs through `dotnet run --project samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`, and `bash tools/scenes.sh cards-50` runs alone, with default counts, on a dedicated interactive desktop: it uses a foreground window and moves the pointer. The matrix is a verification target. It makes no claim about products using custom palettes or about Windows contrast-theme support (owner, Win32UI December epic).
- 2026-12-13 — Retain the existing visual identity and startup defaults. Treat any new appearance as a separate decision (owner, Win32UI December epic).
