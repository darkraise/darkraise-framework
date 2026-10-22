# Task 8.6a — demo token-gallery page — report

## 1. Commit range, suite counts, DRUI020

| Item | Value |
|---|---|
| My commits | `861a65b` (feat: the page) + `219252d` (docs: this report) |
| Full range | `f50421b..219252d` — also contains `877bf34`, a **controller** docs-only commit (brief + gap list + progress) that landed mid-task. Not mine; no file overlap. |
| Suite before (baseline `f50421b`, verified myself) | 6,359 passed / 1 skipped / 0 failed |
| Suite after (`861a65b`) | 6,359 passed / 1 skipped / 0 failed |
| DRUI020 | 800 raw → **400 (÷2)** — unchanged, still at the pin |

Baseline was verified before starting, not taken on trust: it reproduced the brief's
6,359/1/0 exactly.

DRUI020 was measured with `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj -t:Rebuild -m:4`
(rebuild, so the analyzer actually re-ran). That build printed `Build succeeded` and `0` errors —
checked explicitly, not inferred from the diagnostic list. Raw count 800, halved for the terminal
logger's double-emit = **400**, exactly the pin. **Zero** DRUI020 lines mention `Win32UIDemo` or
`TokenGallery`. Nothing was suppressed and no `[ThemeExempt]` was added.

The suite count is unchanged because the change is samples-only; `Darkraise.Tests` compiles no
sample code (see deferral D1).

## 2. What was built

New file `samples/Darkraise.Win32UIDemo/Demos/TokenGalleryDemos.cs`, registered in
`ComponentDemos.All` next to `ThemeDemos.Entries()`. One entry, "Token Gallery"
(`IconKind.SwatchBook`), default "Components" category — the shell re-sorts alphabetically, landing
it at page index 92.

### §3 coverage — every colour token in the section, listed explicitly (no reflection)

| Section | Tokens covered | Specimen |
|---|---|---|
| §3.1 Surfaces | `SurfaceSunken`, `SurfaceBase`, `SurfaceSidebar`, `SurfaceHeader`, `SurfaceRaised`, `SurfaceOverlay`, `Surface1`, `Surface2`, `Surface3` | filled chip |
| §3.2 Foreground | `Foreground`, `ForegroundMuted`, `ForegroundSubtle` | "Sample Aa" set in the colour |
| §3.3 Borders | `BorderSubtle`, `Border`, `BorderHover`, `BorderFocus` | 1px outline |
| §3.4 Accent/semantics | `Primary`, `Destructive`, `Warning`, `Success`, `Info` | 5-chip ramp: base / hover / pressed / on-color / subtle @14% |
| §3.5 Chart colors | `ChartColors[0..4]` | filled chip |
| §3.6 Derived | `SelectionFill`, `SubtleHoverFill`, `HighlightFill`, `OnColorHoverOverlay`, `OnColorPressedOverlay`, `AccentBorderFor(Primary)`, `AccentBorderFor(Destructive)` | alpha composited source-over its real host |
| §3.6 Constants | `DisabledOpacity`, `FocusHaloAlpha`, `FocusHaloWidth` | dimmed-chip pair / focus halo, with the resolved value |

Every row shows the token **name**, its **resolved hex** (with `α<byte>·<pct>` for alpha tokens), and
its **role**. `SubtleForegroundFor(ColorSet)` is exercised as the §3.4 subtle-chip text colour.

### How live resolution is guaranteed (not a snapshot)

Each specimen is a `Control` subclass that overrides `OnPaintContent` and reads
`Tokens` (`Control.Tokens => ThemeManager.Current`, Control.cs:1284) **inside the paint call**.
Colours are passed in as `Func<ThemeTokens, Color>` selectors, so nothing is captured at
construction; there are no cached `Color` fields and no hardcoded hex anywhere in the file. The hex
strings are formatted during paint too, so they cannot go stale independently of their swatch.

This is load-bearing rather than stylistic, and I verified why: `AppShell.NavigateAsync`
(`src/Darkraise.Win32UI/Controls/AppShell.cs:105-123`) caches screens in `_screens[key]` and invokes
`page.ControlFactory!()` exactly **once** per key. A build-time colour read would therefore survive
every subsequent theme switch and silently display a stale value. That same caching is what makes
the runtime check below a genuine discriminator instead of a tautology.

Two extra details the spec required and a naive gallery would get wrong:
- `OnColorHoverOverlay` / `OnColorPressedOverlay` are washes over **on-color** surfaces (caption
  strip, active-tab labels), so their host chip is `Primary.Base`, not `SurfaceRaised`.
- Alpha tokens are painted over an explicitly drawn host surface, so the swatch shows the real
  source-over composite regardless of what happens to sit behind the row.

No reflection is used; the token list is explicit, which also makes coverage reviewable by eye.

## 3. Runtime observation — what I actually saw

Verified with the existing capture harness (`DRUI_CAPTURE_DIR` / `_MODES` / `_PAGES`), which drives
the **real demo exe** and renders through `Window.CaptureClient`'s CPU DC render target. I read the
resulting PNGs directly. The harness sets `ThemeManager.SetTheme(mode)` on the **live** shell and
re-navigates; because navigation is cached, the light capture renders the *same control instances*
the dark capture rendered — a live restyle with no rebuild.

Manifest for both runs confirms the page identity and the switch:

```
default	dark	092	Token Gallery	…png	center=#141518
default	light	092	Token Gallery	…png	center=#F7F8FA
```

`#141518` / `#F7F8FA` are exactly the §3.1 `SurfaceBase` dark/light values.

**Dark.** All seven sections render. Every value matches design-system.md §3 exactly — the full
§3.1 ladder (`#0E0F11`, `#141518`, `#101114`, `#17181C`, `#1B1D21`, `#212429`, `#1F2126`, `#26282E`,
`#2D3037`), §3.2 (`#E8EAED`, `#A5ABB5`, `#6B7280`), §3.3 (`#23252B`, `#2E3138`, `#3D4149`,
`BorderFocus` tracking the accent), and §3.5 (`#14B8A5`, `#5B6EF0`, `#8B7CF6`, `#AB8921`, `#F06292`).
The three foreground samples visibly descend in salience.

**§3.4 ramps.** Chips render base/hover/pressed/on-color/subtle. `Warning`'s on-color resolves to
near-black `#0A0A0A` while the other four get `#FAFAFA` — the §3.4 luminance-0.42 rule visibly
working, not asserted. All on-color hex text is legible on its own fill.

**§3.6 derived.** Alphas match the spec exactly: `SelectionFill` and `HighlightFill` at `α36·14%`,
`SubtleHoverFill` at `α26·10%`, `OnColorHoverOverlay` at `α48·19%`, `OnColorPressedOverlay` at
`α72·28%` — and the pressed wash is visibly one step lighter than hover over the `Primary.Base` host.
I hand-checked the derived arithmetic against the rendered output:
`AccentBorderFor(Primary)` = `#21746E` = `lerp(#2E3138, #14B8A5, 0.5)` exactly, and
`AccentBorderFor(Destructive)` = `#8F4341` = `lerp(#2E3138, #F0564A, 0.5)` exactly.

**§3.6 constants.** `DisabledOpacity 0.45` shows a bright accent chip beside a visibly dimmed twin;
`FocusHaloAlpha 0.25` / `FocusHaloWidth 3px` show a chip wearing a subtle accent halo.

**Light, and the live switch.** The same cached page instance restyled fully in place: all nine
§3.1 rows flipped to the spec's light column (`#EEF0F3`, `#F7F8FA`, `#F2F3F6`, `#FAFBFC`, `#FFFFFF`,
`#FFFFFF`, `#ECEEF2`, `#E3E6EB`, `#D9DDE3`) — chips, hex strings and text together, with no reload.
This is the decisive check: a snapshot-based gallery would have shown dark hexes here, so the page
demonstrably resolves live. White `SurfaceRaised`/`SurfaceOverlay` chips stay legible in light mode
because each fill chip carries a `Border` outline.

Two defects the observation caught and I fixed before committing (both invisible without looking):
1. At the **default** window width the note column was clipped mid-word — rows were 660px against a
   ~608px content column. Rows are now 596px and every note fits.
2. `AccentBorderFor(Destructive)` ellipsized to `AccentBorderFor(Destructiv…` in a 190px name
   column. The name column is now 210px and it renders in full.

Both fixes were re-verified by re-capture at the default size, not assumed.

Process hygiene: the demo exits itself via `MessageLoop.Exit()`; `dotnet build-server shutdown` was
run and `tasklist` confirms no `Win32UIDemo`, `testhost`, or `vstest` process remains.

## 4. Named deferrals

Everything not done, named explicitly:

- **D1 — No suite test pinning gallery coverage.** Not added, and not reachable as things stand:
  `tests/Darkraise.Tests/Darkraise.Tests.csproj` references only `src/` projects, never `samples/`,
  so asserting "the gallery lists every §3.6 token" would require a new `ProjectReference` from the
  test assembly to the demo **WinExe** plus `InternalsVisibleTo` on the sample. That is a test-infra
  change well outside a demo-page task, so I left it. **Consequence:** a token added to
  `ThemeTokens` in future will not automatically fail a test if no gallery row is added for it.
- **D2 — Non-colour token groups are out of scope.** The page covers §3 (colour) only, per the brief.
  §4 typography, §5 space/size/radius/elevation, and §7 motion tokens have no specimens here.
- **D3 — `SubtleForegroundFor` has no row of its own.** It is exercised as the §3.4 subtle chip's
  text colour but has no dedicated labelled row; it is a §3.4 recipe, not a §3.6 table token.
- **D4 — No horizontal-narrowing responsiveness.** Rows are fixed-width (596px) and will clip if the
  shell's content column is narrowed below that (e.g. dragging the window very narrow). The trim
  ellipsis degrades it gracefully rather than corrupting the layout. Matches existing demo pages,
  which use fixed 680px cards.
- **D5 — Only the `default` preset / `Neutral` surface palette was captured.** Both **modes** (dark
  and light) were verified. Accent-preset and surface-palette switching is wired through the same
  live `Tokens` read and the accent-tracking rows (`BorderFocus`, `ChartColors[0]`,
  `AccentBorderFor`) are built to show it, but I did not capture a non-default accent, so I am not
  claiming it as observed.
- **D6 — `Radius` axis not observed.** Chips use `MathF.Min(t.RadiusSm, ChipH / 2f)`, so they should
  follow the radius axis, but I did not capture a radius switch and do not claim it as verified.

## 5. Where the brief proved wrong / needed correction

The brief's central premise **held**, and I checked it rather than assuming: there is no
token-gallery page in the tree, `Demos/ThemeDemos.cs` has zero token/specimen content, and no file
matched `tokengallery|token gallery|specimen` outside `docs/win32ui/reviews/`. The task was real, so
I implemented it. Every §3 token named in the brief exists on `ThemeTokens` under the name given.

Corrections and findings worth recording:

- **A brief instruction was not followable as written.** The brief says "`Darkraise.Win32UI` must
  stay NativeAOT-compatible … the demo sample is less strict", implying sample-side latitude. In
  fact the sample has *less* API access than assumed: `InternalsVisibleTo` on
  `Darkraise.Win32UI.csproj` covers **only `Darkraise.Tests`**, so `Control.UsesBoxModel` (internal)
  is unreachable from `samples/`. This turned out not to matter — `VisualTreeRenderer.RenderNode`
  guards only on `Visible`/`Width`/`Height` and calls `OnPaintContent` unconditionally, so an
  explicitly-sized `Control` paints without the box model — but any future sample-side custom control
  hits the same wall. Note this file is the **first** `Control` subclass in `samples/`; the
  `protected override` of a `protected internal` member across assemblies compiles fine.
- **Doc/code drift the gallery surfaces (pre-existing, NOT introduced, NOT fixed here).**
  design-system.md §3.4 lists `Primary` dark base as **`#14B8A6`**; the live token renders
  **`#14B8A5`** (one off in blue). The gallery faithfully reports the live token, which is exactly
  what a token gallery is for. This is a doc-vs-palette discrepancy, out of scope for this task, and
  I did not touch either side. Flagging it for the ledger.
- **A framework constraint worth knowing for future capture work.** `Window.cs:1272-1273` clamps
  `ptMaxTrackSize` to the monitor **work area**, so a capture window cannot be grown past it — a
  request for 2400px tall yielded ~1384px. The `CaptureHarness` therefore cannot capture a page
  taller than the work area in one frame; I worked around it by temporarily reordering sections to
  bring each below-the-fold section to the top. **This is why the harness alone cannot prove a long
  page renders end-to-end.**
- **Temporary verification aid, fully reverted.** To see the whole page in one frame I briefly added
  a `DRUI_CAPTURE_SIZE` env-var resize to `samples/Darkraise.Win32UIDemo/App.cs`. It was reverted via
  `git checkout` before committing and is **not** in the commit; `App.cs` is untouched in
  `f50421b..861a65b`. The temporary section reordering was likewise restored to canonical §3 order
  and verified with `rg` before commit.
