# Win32UI Showcase Apps — track plan (2026-07-17)

Build the mockup's five showcase screens as real running applications, proving the framework's
consumer surface end-to-end. Specs (committed, one per app + shared architecture):
`docs/superpowers/specs/2026-07-17-showcase-{dashboard,photo,datamanager,settings,code-editor,shared}.md`.
The shared doc is BINDING where specs conflict.

## Architecture (decided)

One project `samples/Darkraise.Win32UIShowcase`: launcher `App : DarkraiseApplication` with a
card-grid `LauncherViewModel`; each app opens in its OWN top-level Window via the shared
`ShowcaseWindows` helper (`OpenScreen<TVm>` for MVVM apps, `Open(factory)` for view-first);
`ShutdownMode.OnLastWindowClose`; relaunch activates the existing window; `PersistTheme = false`.
Deterministic seed data per app (no shared seed module — domains don't overlap). AOT-publishable.

## Stages

- [ ] **Stage 0 — framework gaps + scaffold.** Framework items first (src, full test+review rigor,
  DRUI020-at-error applies): FW-1 `Label.Mono` (BLOCKS — 4-5 apps assume it; window-shell.md
  mandates mono status cells); FW-2 `SidebarItem.Trailing` Control slot (small); FW-3 Menu bottom
  separator (VERIFY against the shipped Menu first — fix only if the gap is real); FW-4
  `Chart.SliceColors` (palette fallback). Then the showcase scaffold: csproj + slnx entry, launcher
  shell, `ShowcaseWindows`, and the shared pieces with ≥2 consumers (`StatusBarPanel` 24px canon,
  `AppMark` gradient tile, `PlaceholderPane`, `KbdChord`, `FocusHotkey` over `Window.PreviewKeyDown`
  (Window.cs:209), `DirtyTabHeader`, `ToolbarSeparator`, `CardHead`, capture wiring).
- [ ] **Stage 1 — Settings** (lowest risk; validates scaffold + MVVM + ThemeModeTile/AccentSwatchRow
  app-locals).
- [ ] **Stage 2 — Automation dashboard** (charts, stat tiles, jobs table; MVVM).
- [ ] **Stage 3 — Code editor** (CodeDisplay in a real shell; DECIDES FW-3 cheaply).
- [ ] **Stage 4 — Data manager** (DataGrid-heavy; date-range composite app-local).
- [~] **Stage 5 — Photo editor workspace: DEFERRED (user decision, 2026-07-17).** The real
  photo-editor proof of the framework is **darkfoto** (separate repository,
  `D:\Repositories\_local_projects\darkfoto`), whose stated purpose includes stress-testing
  darkraise — a showcase duplicate adds cost without new evidence. The spec
  (`2026-07-17-showcase-photo.md`) stays committed as reference input for darkfoto; the app-local
  PhotoCanvas gap dies with the deferral. The launcher's Photo card is REMOVED in Stage 2 (the
  next stage touching the launcher); the showcase ships four apps.
- [ ] **Track gate** — whole-track review; AOT publish including the showcase; both-theme captures
  of the four app windows + launcher; ledger + darkmem milestone.

## Process (the roadmap's proven regime, minus the retired load throttle)

Per stage: brief (cites the spec + shared doc; brief-is-a-hypothesis clause) → fresh implementer →
RUNTIME verification (launch the real app and interact — the BIOS is fixed, real windows and full
parallelism are fine; suite runs no longer need capped settings) → opus review with vacuity checks →
fix rounds. Commits local-only; user pushes. Zero-HWND rule still governs the xUnit suite (the
armed guard); showcase apps are exes and open real windows by design. Every deferral NAMED.
App-local BLOCKS stay in their app's stage; the merged 7-item follow-up backlog rides the track
gate.
