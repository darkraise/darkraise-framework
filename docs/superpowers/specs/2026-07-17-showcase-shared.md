# Showcase apps — shared architecture

Date: 2026-07-17 · Track: Win32UI SHOWCASE APPS · Role: architecture review across the five app specs

Sources (all read in full):
`2026-07-17-showcase-dashboard.md` · `2026-07-17-showcase-photo.md` · `2026-07-17-showcase-datamanager.md` ·
`2026-07-17-showcase-settings.md` · `2026-07-17-showcase-code-editor.md`

Framework claims in this document were re-verified against source where specs disagreed; citations inline.

---

## 1. Launcher + multi-window shell shape

One project, one process, one launcher, five sibling top-level windows. This section is the binding
answer to the dashboard spec's "mirror however the launcher track decides" and the code editor's
"launcher spec's matrix".

### 1.1 Project

- **Single csproj:** `samples/Darkraise.Win32UIShowcase/Darkraise.Win32UIShowcase.csproj` (does not
  exist yet — this track creates it). Mirrors `Darkraise.Win32UIDemo` settings: `net10.0`,
  `IsAotCompatible`, `AllowUnsafeBlocks` if the demo has it, DRUI020 analyzer on.
- **Folders/namespaces:** `Launcher/`, `Shared/`, `Dashboard/`, `PhotoEditor/`, `DataManager/`,
  `Settings/`, `CodeEditor/` → `Darkraise.Win32UIShowcase.{...}` (matches every spec's stated
  namespace).

### 1.2 Launcher

- `App : DarkraiseApplication`; `Configure` registers the showcase assembly for `[ViewModel]`
  scanning (needed by Dashboard, DataManager, Settings).
- `[RootViewModel] LauncherViewModel : DarkraiseScreen` + `LauncherView : ViewBase<...>`: a card
  grid of five `ShowcaseAppDescriptor`s (key, title, one-line description, `IconKind`, open
  delegate). Clicking a card opens that app's window via §1.4.
- Showcase application config sets **`PersistTheme = false`** (settings spec) so every run boots in
  a known theme — a global capture-reproducibility requirement, owned by the launcher.

### 1.3 Window lifetime (identical in all five specs — canon)

- Every app opens as its **own top-level `Window`** (never `WindowDialog`), via `Show()`, non-modal.
- `Window.ShutdownMode = ShutdownMode.OnLastWindowClose` (static, set once by the launcher app).
  Closing any app window never exits the process; closing the launcher while apps are open leaves
  them alive; the process exits when the last window closes. All acceptance checklists ("closing it
  returns to a live launcher") follow from this.
- **Re-launch = activate:** the open helper keeps a `Dictionary<string, Window>` of live app
  windows by descriptor key; clicking an already-open app's card activates/restores the existing
  window instead of duplicating it. (No spec covers double-launch; this is the ruling.)

### 1.4 Two hosting idioms, one entry point

The track intentionally splits MVVM vs view-first (photo and code editor both call this out):

| App | Idiom | Shell |
|---|---|---|
| Dashboard | MVVM | `DashboardShellViewModel : AppShellViewModel` hosted in `AppShellView` (both exist: `src/Darkraise.Win32UI/Mvvm/AppShellViewModel.cs`, `AppShellView.cs`) |
| Data manager | MVVM | `DarkraiseScreen` + `ViewBase`, own `Window` + `Sidebar` composition (AppShell deliberately not used — needs titlebar menu + footer) |
| Settings | MVVM | `DarkraiseScreen` + `ViewBase`, own `Window` + `Sidebar` |
| Photo editor | View-first | `PhotoEditorWindow` factory, plain state class + C# events |
| Code editor | View-first | `CodeEditorWindow : Window` subclass, `EditorWorkspace` state class |

Both idioms flow through one shared helper (§2.2):

```csharp
// MVVM path: resolve VM, locate/construct view, host in a configured Window
ShowcaseWindows.OpenScreen<SettingsViewModel>(resolver, "Halcyon — Settings", new Size(980, 764), min: new Size(800, 600));
// View-first path: app supplies the Window factory
ShowcaseWindows.Open("photo", () => PhotoEditorWindow.Create());
```

The helper owns: window creation, title, `MinimumSize`, titlebar icon (stock icon or shared
`AppMark`, §2.4), `Show()`, and the activate-on-relaunch map. Apps own everything inside the window.

### 1.5 Theme policy

`ThemeManager` is process-global. Settings' theme tiles/accent swatches, Photo's View → Toggle
theme, Data manager's View → Light/Dark/System, and Code editor's View → Theme all mutate the same
manager, and **every open showcase window re-themes live — accepted and demonstrated, not a bug**
(settings spec's wording; the others are consistent). Dashboard has no per-app toggle and inherits
whatever is current. Both-theme captures for any app may therefore be driven from any theme entry
point; the capture harness (§2.9) uses the launcher's.

---

## 2. Shared infrastructure (build once, in `Shared/`)

Rule applied: only items **two or more specs genuinely need**. Per-app custom controls
(PhotoCanvas, ThemeModeTile, AccentSwatchRow, curves well, date-range composite) stay app-local.

### 2.1 Determinism contract — a convention, NOT a shared seed-data module

The five domains (jobs, photos, users, settings, code) share no data, so there is no shared seed
module; each app owns its `SeedData.cs`. What IS shared is the contract every spec already states
piecemeal, promoted to track law:

- Literals preferred; where generation is used, `Random` with a fixed seed (DataManager uses
  `Random(42)`), fixed name/domain tables.
- **No wall-clock reads.** Relative times come from a fixed anchor constant (DataManager:
  `2026-07-06T14:00`); "Refreshed 09:41:22" / "Last saved 2 min ago" are literals.
- **No ambient timers.** Progress values are frozen (dashboard 64% row, photo 64% export). The only
  sanctioned exceptions: Code editor's one-shot ~4s analysis spinner (causality demo; captures wait
  for it to finish) and Toast auto-dismiss.
- No I/O, no network, no reflection outside the ViewModel-scanning seam (AOT).

### 2.2 `ShowcaseWindows` — window bootstrap helper *(needed by all 5)*

As specified in §1.4. Also exposes `CloseAll()` for the capture harness.

### 2.3 `StatusBar` composition helper *(needed by all 5)*

Every spec composes the same thing (Panel `SurfaceHeader` + 1px top `BorderSubtle` + label cells),
at five different heights — resolved in §4.3 to the doc-canonical **24px `CellSm`** bar per
`docs/win32ui/design/window-shell.md` §StatusBar (line 511+). Build one helper:

- `StatusBarPanel.Build(leading, center, trailing)` — three zones per the doc; leading flexible +
  end-truncated, trailing fixed intrinsic-width cells.
- Cell factories: text cell (Small 12 `ForegroundMuted`), **mono cell** (Cascadia Mono per the doc,
  needs FW-1), dot+text cell (8px semantic disc — dashboard "Connected", DataManager dot idiom),
  hover/interactive cell (`Surface2` hover per doc — Code editor), inline-progress cell (fixed
  120px, 4px track — Photo's export), divider (1px `BorderSubtle`, inset).

Consumers: Dashboard (5 segments), Photo (X/Y, dims, color chip, progress, zoom), DataManager
(counts + sync), Settings (version/identity/saved), Code editor (Ln/Col, problems, spinner, cells).

### 2.4 `AppMark` — letter-tile titlebar icon *(needed by 4: Photo "Df", DataManager "N", Settings "H", Code editor "D")*

One small control: rounded-rect (RadiusSm), **Primary → Primary.Pressed vertical gradient** fill
(both tokens; design-system §11 calls this free), centered bold letter label, size parameter
(16–20px). Resolves the gradient-vs-solid contradiction (§4.4). Dashboard keeps its stock
`IconKind.Zap` tint — not a consumer.

### 2.5 `PlaceholderPane` — canonical empty state *(needed by 3: Dashboard's 5 nav pages, DataManager's 6 nav pages, Code editor's 4 rail panels)*

`PlaceholderPane.Build(IconKind icon, string line, string? hint = null, Button? action = null)` —
centered, per the design system's canonical empty state (icon + one line + optional hint + optional
secondary action). Ends the three slightly-different descriptions (§4.6).

### 2.6 `KbdChord` *(needed by 3: Dashboard search "Ctrl K", DataManager search "Ctrl · K", Settings shortcuts card)*

`KbdChord.Build(bool plusSeparators, params string[] keys)` → HStack of one `Kbd` **per key**
(§4.5 ruling), 2–4px gap, optional 11px subtle "+" labels (Settings' shortcut rows).

### 2.7 `FocusHotkey` — window-scoped shortcut wiring *(needed by 3: Dashboard Ctrl+K, DataManager Ctrl+K, Settings "/")*

Thin helper over the **verified** seam `Window.PreviewKeyDown`
(`src/Darkraise.Win32UI/Controls/Window.cs:209`, `event Func<KeyChord, bool>`; `KeyChord.cs:5`
documents it as exactly this: "so apps can implement global shortcuts"):
`FocusHotkey.Attach(window, chord, targetInput)`. Resolves contradiction §4.1 — the search
hotkeys are real in all three apps, including Dashboard.

### 2.8 `DirtyTabHeader` — tab HeaderTemplate factory *(needed by 2: Photo, Code editor)*

`Func<TabItem, Control>` building icon + label + trailing affordance: 6px `ForegroundMuted` dot
when dirty; close button when clean/hovered (Code editor's richer variant is the superset — Photo
uses the dot-only configuration with `IsClosable = false`).

### 2.9 Capture harness wiring *(needed by all 5)*

One entry reusing the demo's `CaptureHarness` / `DRUI_CAPTURE_DIR` pattern: for each app —
open via §1.4, wait idle (Code editor: wait out the 4s spinner), capture, flip theme via
`ThemeManager`, capture, close. Every spec's acceptance checklist demands exactly this pair.

### 2.10 Minor shared helpers *(2 consumers each — build as one-liners in `Shared/`, skip ceremony)*

- `ToolbarSeparator(height)` — fixed 1×N `BorderSubtle` panel (Photo options bar 1×16, DataManager
  selection bar 1×18). Mandatory instead of vertical `Divider` (unbounded-height gotcha, recorded
  in both specs and file-memory).
- `CardHead(icon, title, trailing)` — Inline: 14–16px muted icon + 600-weight title + optional
  right-docked control (Photo's 5 manual card headers, Settings' 5 card heads incl. "Restore
  defaults" trailing button).

**Explicitly NOT shared:** filter/toolbar rows (contents diverge too much — convention only:
`Inline`, gap 8, spacer idiom), seed data (§2.1), sidebar composition (AppShell for Dashboard,
manual for the rest — genuinely different shapes), dialogs.

---

## 3. Merged gap list (deduplicated)

Severity legend: **BLOCKS** = a must-work interaction or hero visual cannot ship without it;
**COSMETIC** = visible deviation with an acceptable fallback.

### 3.1 Framework changes — do in stage 0 (§5)

| # | Gap | Apps affected | Severity | Minimal proposal |
|---|---|---|---|---|
| FW-1 | `Label` has no mono-font option (verified: no `Mono`/`FontFamilyMono` in `Label.cs`; only `Kbd` reaches it) | Photo (flags it), **plus silently assumed by** Dashboard ("Refreshed" mono), Settings ("125%", "2 min ago" mono), Code editor ("Ln 46, Col 30"), DataManager status bar — and window-shell.md *mandates* mono numeric status cells | **BLOCKS** (4–5 apps; the doc requires it) | `bool Mono` on `Label` switching face to `Tokens.FontFamilyMono` + `LabelBuilder.Mono()`. Photo's spec has the design; build first. |
| FW-2 | `SidebarItem` has no trailing slot | Dashboard (Jobs "3"), Settings (Notifications "3") | COSMETIC (both offered omission) | `public Control? Trailing { get; set; }` right-docked (Dashboard's shape wins over Settings' `TrailingText` string — more general; a Badge convenience extension covers both). Optional `ShellPage` badge-text forwarding for AppShell (Dashboard only). Two consumers + tiny ⇒ build. |
| FW-3 | `Menu` paints a standalone bottom separator (`Menu.ComputeBoxStyle`) that may clash inside `WindowTitleBar.Content` | Photo, DataManager, Code editor (all three menu-title-bar apps) | COSMETIC, but 3 apps | Verify visually in the **first** menu-titlebar app built (Code editor, §5). If it clashes: `bool ShowBottomSeparator` on `Menu` (default true). Do not add speculatively. |
| FW-4 | Donut per-slice semantic colors — `Chart.VisibleSlices()` always uses `Tokens.ChartColors` | Dashboard only | COSMETIC (palette fallback documented in its spec) | `public Color?[]? SliceColors` on `Chart`, label-index-aligned, null ⇒ palette slot; one resolve-site change, legend/tooltip already consume the resolved color. Single consumer but hero-visible + small ⇒ build; if it slips, ship palette + note deviation. |

### 3.2 Accepted omissions / adaptations — no framework change this track

| Gap | Apps | Ruling |
|---|---|---|
| ComboBox leading icon in trigger | Dashboard (funnel), Settings (globe/moon) | **Omit in both** (each spec's own lean). Two consumers exist, but both authors judged it garnish; log `IconKind? LeadingIcon` as a follow-up, revisit only on real consumer demand. |
| Badge with live spinner | Dashboard | Static `IconKind.LoaderCircle` — also required by the determinism contract (§2.1). |
| Compact 24px ComboBox ramp | DataManager | Use default 32px. |
| Tooltip with embedded Kbd chip | Photo | **Plain text** ("Clone stamp — S") for all tools — consistent, zero custom Popover work. |
| Whole-row transactional grid editing | DataManager | Per-cell `EditorKind` editing (Email/Role) + the edit dialog — the framework idiom stands in. |
| SegmentedControl custom segment content | Settings | App-local `ThemeModeTile` selectable cards. |
| UI/interface scale | Settings | Slider is model-only dressing; no scale capability invented. |
| Overview ruler ticks | Code editor | `ShowMinimap = true` stands in. |
| Diagnostic gutter dot | Code editor | Squiggle + hover + status counts carry it. |
| Tab-strip trailing actions | Code editor | Drop split-editor; `TabOverflowMode.Menu` covers "more". |
| Signature-help pager ("1 of 2") | Code editor | Seed one signature. |
| Status bar / options bar / selection bar controls | all | Not gaps — sanctioned Panel compositions (§2.3 helper). |

### 3.3 App-local builds required (no framework change; listed so nobody re-litigates)

| Build | App | Severity |
|---|---|---|
| `PhotoCanvas : Control` via `OnPaintContent` + mouse overrides (checkerboard, scene, 8-handle crop) | Photo | **BLOCKS** the app; it *is* the app — showcases the extensibility seam |
| Date-range composite: bordered trigger + `Popover` + `Calendar(SelectionMode.Range)` | DataManager | **BLOCKS** a must-work filter; Calendar Range verified present, only the trigger is missing |
| `ThemeModeTile` ×3, `AccentSwatchRow` (+ ColorPicker popover custom swatch) | Settings | BLOCKS its hero interaction |
| Curves well + histogram custom-paint fallback | Photo | COSMETIC (dressing) |

### 3.4 Framework follow-up backlog (post-track, none scheduled here)

`DateRangePicker` promotion · `ShowMinimapMarks` · `ShowDiagnosticGutter` ·
`TabControl.TrailingContent` · multi-signature `ISignatureHelpProvider` · `Collapsible.HeaderContent`
· `ComboBox.LeadingIcon`.

---

## 4. Contradictions between specs — rulings

1. **Window-level hotkey seam — Dashboard is wrong; DataManager/Settings win.** Dashboard: "no
   window-level accelerator seam exists … verified in InputRouter; do not build one" (Ctrl K
   visual-only). DataManager: "Ctrl+K focuses the search box via `Window.PreviewKeyDown`."
   Re-verified: **`Window.PreviewKeyDown` exists** (`Window.cs:209`) and `KeyChord.cs:5` documents
   it as the global-shortcut seam. Ruling: all three search hotkeys are real via the shared
   `FocusHotkey` helper (§2.7); Dashboard's Ctrl+K upgrades from dressing to working, and its §5
   dressing note is superseded.
2. **AdornedInput slot names — Prefix/Suffix win.** Settings says "Leading/Trailing"; verified API
   is `Control? Prefix` / `Control? Suffix` (`AdornedInput.cs:81,88`). Same slots, naming drift
   only. (Settings' "sidebar header slot" is fine — `Sidebar.Header` exists, `Sidebar.cs:157`.)
3. **Status bar height — the doc wins, 24px everywhere.** Specs chose 26 (Dashboard), 32 (Photo),
   28 (DataManager), 28 (Settings), 24 (Code editor, explicitly citing "the doc wins").
   `window-shell.md` §StatusBar canonizes `CellSm` (24px), `SurfaceHeader`, 1px top hairline, and
   "exactly one status bar height". Ruling: all five use the §2.3 helper at 24px. Photo's export
   progress maps onto the doc's inline-progress cell (120px, 4px track) — no tall bar needed.
4. **Titlebar app mark: gradient vs solid — gradient wins, via the shared control.** DataManager +
   Code editor spec Primary→Primary.Pressed gradients; Settings dropped the gradient as "not worth
   custom paint"; Photo used a solid Primary panel. Once `AppMark` (§2.4) exists, the cost
   objection dissolves; all four letter-mark apps use the gradient tile. Settings' §8.6 deviation
   note is superseded.
5. **Kbd chord rendering — one `Kbd` per key wins.** Dashboard: single Kbd "Ctrl K"; DataManager:
   two Kbds; Settings shortcuts: per-key + "+". Per-key matches the mockup CSS and Settings' own
   shortcut card; Dashboard's search suffix becomes `KbdChord("Ctrl", "K")` (§2.6).
6. **Empty-state composition — the design-system canonical form wins** (icon + one line + optional
   hint + optional secondary action), delivered by `PlaceholderPane` (§2.5). Dashboard's "secondary
   action button", DataManager's "text + hint", and Code editor's "icon + line" are all
   configurations of it.
7. **Not contradictions, recorded as intent:** MVVM (Dashboard/DataManager/Settings) vs view-first
   (Photo/Code editor) is the track's deliberate matrix (§1.4). AppShell used only by Dashboard is
   deliberate — the other shells need titlebar menus/footers AppShell doesn't model. Per-mockup
   window sizes/min-sizes differ legitimately.

---

## 5. Build order

**Stage 0 — shared foundation (before any app):** create the csproj + launcher (§1) + `Shared/`
helpers (§2), land FW-1 (`Label.Mono`) and FW-2 (`SidebarItem.Trailing`) framework PRs, land FW-4
(`Chart.SliceColors`) if cheap, defer FW-3 until Code editor's visual check. Suite + DRUI020 green.

Then, simplest → hardest:

| # | App | Why here |
|---|---|---|
| 1 | **Settings** | Smallest surface: one window, one screen, no DataGrid/Chart/custom canvas; everything stock plus two small app-local controls. First MVVM template through the launcher — validates `ShowcaseWindows`, status bar, `FocusHotkey`, FW-1/FW-2 immediately. Its live-theming hero also proves cross-window re-theme, which every later app's capture flow depends on. |
| 2 | **Dashboard** | Shell comes free (`AppShellViewModel`/`AppShellView` are stock); Chart and DataGrid exercised on happy paths (selection column, custom cells, no editing). Debuts `PlaceholderPane` and Toast; consumes FW-4. Second MVVM app cements the pattern cheaply. |
| 3 | **Code editor** | Looks big but `CodeDisplay` built-ins (completion, find bar, folding, diagnostics, breadcrumbs, minimap) carry the hero; app code is shell + small pure providers. Debuts view-first idiom, the menu-in-titlebar pattern (**decides FW-3** before the two remaining menu apps), and `DirtyTabHeader`. |
| 4 | **Data manager** | Broadest stock-control integration and the longest must-work list: grid editing + tri-state selection + sorting + paging + filters + bulk bar + dual view + three dialog flows + the date-range composite. Every piece is framework-supported, but the interaction matrix is the widest — do it with all shared infra and the menu verification already banked. |
| 5 | **Photo editor** | Hardest: the most bespoke code with the least framework leverage — procedural scene painting, 8-handle aspect-constrained crop drag, adjustment tint pipeline, zoom-fit math, layer-driven repaints, curves well. Self-contained risk, so it goes last, when the shared shell/status/helpers are proven and nothing else is blocked behind it. |

Rationale for the shape overall: front-load the two apps that validate shared infrastructure and
framework changes with the least app-specific risk (1–2), decide the one cross-cutting visual
unknown (FW-3) in the cheapest menu app (3), then spend the remaining budget on the two apps whose
difficulty is intrinsic (4–5) rather than infrastructural.
