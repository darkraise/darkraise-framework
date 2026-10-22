# Stage 3 report — Code editor showcase app ("Darkraise Studio")

Date: 2026-07-17 · Branch: `feat/win32ui-framework` · Commit range: `9fb9acc..936a33b`
(8 commits of mine: `9fb9acc` ShowFindBar(query), `289cdae` scaffold seams, `8446597` the app,
`f6e35e3` tests, `8f6f046` Menu.ShowChrome (FW-3), `4081658` find-bar click focus,
`369f7ad` middle-button routing, `936a33b` header hit pass-through) + this report commit.
Local-only, not pushed. The controller's `559bad8`/`1c1219d` ledger commits sit beneath — no
conflicts. NOTE: the session that started this stage was killed by a session limit after the
read/verify phase; all implementation happened in the resumed session against the same baseline.

## Baseline

Verified at `559bad8` (= the briefed `114f53d` + one docs ledger commit) before any change:
**6,488 passed / 1 skipped / 0 failed**. Tree clean.

## Spec section by section

### §2 Anatomy — BUILT

1200×760 min 900×600, opened non-modal via `ShowcaseWindows.Open("code-editor",
() => new CodeEditorWindow(), AppIcon)` (view-first; `Open` gained the optional icon parameter —
scaffold seams commit). Root `DockLayout`: 24px `StatusBarPanel` bottom, 48px collapsed `Sidebar`
rail left (`CollapsedWidth = ExpandedWidth = 48`, no toggle), 224px `SurfaceSidebar` panel host
left (explorer + 4 placeholder panes stacked, swapped by `Visible`), `TabControl` fill. Title bar:
`WindowTitleBar { Icon = AppMark "D" (18px), TitleVisible = false, Content = DockLayout }` — menu
docked left at its measured intrinsic width (an unsized `Menu` fills whatever width it is offered),
centered muted 12px title label (hit-test-inert, HTCAPTION drag preserved). Status bar is the
doc-canonical 24px `CellSm` bar. Breadcrumbs/find bar/completion/signature/folding/diagnostics/
inlays/lens are all `CodeDisplay` built-ins, per spec.

### §3 Control inventory — BUILT, adapted line-items below

Stock controls throughout; all colors resolve from `Tokens.*`/`ThemeColor` (DRUI020-at-error
silent on every build; the only gradient is the shared `AppMark`, and the rail count disc uses
`Tokens.Primary.Base`/`Primary.Foreground` — the Badge recipe's tokens).

- **Rail badge (spec: Badge overlay wrapping the SidebarItem) — adapted.** `SidebarSection.Items`
  and the sidebar's collapse sync recognize only direct `SidebarItem` children (SidebarSection.cs:92-111),
  so a `Badge`-wrapped item falls out of both. App-local `BadgedSidebarItem : SidebarItem` paints a
  14px count disc in `OnPaintForeground` instead — stock rail behavior preserved.
- **Help→About (spec: AlertDialog) — corrected to `ModalDialog`.** `AlertDialog.Variant` is guarded
  to Destructive/Warning (AlertDialog.cs:88-97) — it is a destructive-confirm control, wrong voice
  for About. `View.ModalDialog(title, body, OK)` used instead.
- **Menu toggles** — `MenuItem` has no checkable state (no `IsChecked`, no `Click`; `ICommand` only).
  View-menu toggles reflect state via `Icon = IconKind.Check` (dropdowns read `Items` live at open;
  verified live: the checkmark tracks the Minimap toggle).
- **`DirtyTabHeader` (Stage-0 scaffold, first consumer)** — evolved to a live, refreshable header
  view: `TabControl` invokes a `HeaderTemplate` exactly once per tab and exposes no rebuild API
  (TabControl.cs:474-492), so the factory now returns a `HeaderView : Panel` that
  `DirtyTabHeader.Refresh(header)` re-renders in place (dot ↔ close button swap, rename pickup,
  `RequestHostLayout`). The window captures header instances at factory time and refreshes them from
  `EditorWorkspace.DirtyChanged`.
- Hover-swap (dirty dot → close button on hover, spec §5.6's parenthetical) — **dropped by design**:
  under the deepest-hit input model, entering a swapped-in close button fires the header's
  MouseLeave, which would swap the button back out under the cursor (a self-oscillation).
  Middle-click closes dirty tabs; the §3 static rule (dot when dirty, × when clean) ships.
- Status cells: `MonoCell` for Ln/Col (FW-1 consumed), `InteractiveCell` ghost buttons for
  branch/problems/Spaces/UTF-8/CRLF/C# (hover feedback verified live), `NotificationBell` inert,
  `Spinner` Sm/Muted in a `Transition(Fade)` cell.

### §4 Data model + seed — BUILT exactly, pinned by tests

`SeedData` (const raw strings): CodeEditor.cs is 59 lines with `OnKeyDown` at lines 28–48
(1-based), the `evt` error on line 33, exactly two case-insensitive "session" matches (lines
18/50 — the find seed yields "1 of 2"), and the two inlay call sites (`ScrollBy(1)`,
`InsertLine(false)`). Baselines differ by exactly one line for both dirty documents (CodeEditor.cs:
`e.Handled` → `evt.Handled`, so the change gutter lights the same line the squiggle lands on).
Diagnostics are ANCHORED — columns computed by locating the tokens (`evt`, `_cache`, `auto`), not
hardcoded. Tree exactly as mocked; 3 git-marked files (M/U/M) feed the rail badge "3";
Direct2D/Theming/tests boot collapsed. `WorkspaceNode` gained a `StartCollapsed` init property
beyond the spec'd positional shape. Tabless tree files open as readonly placeholder documents.
No clocks, no RNG; the one-shot ~4s analysis timer is the track's sanctioned exception.

### §5 Interactions — ALL must-work items observed live (39 screenshots in the session scratchpad)

1. **Editing** — typing/undo/redo real; edits flip the tab dot via `StateChanged` → workspace
   dirty compare → `DirtyTabHeader.Refresh`; File→Save (and Ctrl+S via `PreviewKeyDown`) clears
   the dot and re-baselines the change gutter (observed: dot → × swap, gutter cleared).
2. **Completion + signature help** — typing `e.Ke` opens the popup with the five typed members
   (Detail column: Key/char/int/KeyData/int, on top via `SortPriority -100`); typing `Complete(`
   opens signature help with "KeyEventArgs source" highlighted; auto-close brackets and occurrence
   highlighting observed. The auto-trigger is APP-LOCAL: `EditorCodeDisplay` overrides `OnChar`
   and calls the public `TriggerCompletion()` in member-access position — the framework triggers
   only on Ctrl+Space, and the session/filtering/acceptance are the stock built-ins. ~40 lines on
   public seams; judged in the showcase's extensibility-proof spirit rather than a deviation.
   **Adaptation**: the popup also lists document-word candidates below the five members (built-in
   providers stay registered; my items outrank and dedupe over them).
3. **Find/replace** — Ctrl+F opens the bar pre-filled "session" reading **"1 of 2"** (new
   framework seam `ShowFindBar(string query)`, TDD'd; the app wraps to match 1 because `Find`
   selects at-or-after the caret, which boots at line 46 past occurrence 1). F3 cycles with wrap;
   replace-row expand, typing "meeting" into the replace field, and Replace all verified live
   (after the click-focus fix — see framework changes); counter/live-search/toggles built in.
4. **Folding** — gutter chevrons + View→Fold All/Unfold All (class collapsed 12→59 with `⋯`).
   **Deviation**: no fold keyboard shortcut exists in CodeDisplay (spec's "Ctrl+Shift+[" assumed
   one); the menu items wired to the public `FoldAll()`/`UnfoldAll()` carry it.
5. **Multi-caret** — Ctrl+Alt+Up/Down handled by CodeDisplay (Input.cs:785-788); also exposed as
   wired Selection-menu items with shortcut text. Not seeded, per spec.
6. **Tabs** — click to switch (state preserved; content is detached, not disposed), middle-click
   close, drag reorder — all verified live AFTER two fixes (below); each tab hosts its own editor.
7. **Tree navigation** — expand/collapse; clicking CheckBox.cs opens a readonly placeholder tab;
   clicking an open file activates its tab (no duplicates); "Collapse folders" header button
   collapses all nodes (recursive `IsExpanded=false` + `RefreshNodes()` — no framework CollapseAll
   exists).
8. **Activity rail** — marker follows clicks; Search/SCM/Run/Extensions swap to `PlaceholderPane`
   empty states; Settings opens the shared `ThemeSettings` (Lg) in a `Popover` (RightEnd, the
   framework ThemeSwitcher recipe) — used live to flip the theme.
9. **Menu bar** — real `MenuPopup` dropdowns; wired: File→Save/Exit, View→Minimap/Word wrap/
   Whitespace/Indent guides (apply to all editors)/Fold All/Unfold All/Toggle Theme, Selection→Add
   Cursor Above/Below, Help→About. Everything else present + disabled (ForegroundSubtle rows).
10. **Status bar** — Ln/Col live from `CaretLine/CaretColumn` on `StateChanged` (mono); problems
    cell recomputes on publish ("⊗ 0 ⚠ 0" → "⊗ 1 ⚠ 2"); the spinner cell shows ~4s then fades
    (`Transition.Show=false`) and the cell is REAPED 600ms later — a hidden `Spinner` keeps
    ticking (FrameScheduler drops only `OwnerWindow==null`); only disposal unregisters it.
    **Deviation**: boot caret reads "Ln 46, Col 9", not the mockup's "Col 30" — `GoToLine` lands
    on the first non-whitespace column and no column-precise public caret API exists. Also:
    the boot `GoToLine` must be re-posted via `MessageLoop.BeginInvoke` — at construction the
    editor has no viewport, so the ctor call places the caret but cannot center the line.
11. **Breadcrumbs** — follow the caret through the app's `CSharpOutlineProvider` (a tiny live
    line-scanner registered after `ClearDocumentSymbolProviders()` — the default IndentSymbolProvider
    would otherwise win). **Deviation**: crumbs are paint-only in CodeDisplay (no click handler
    exists); Ctrl+Shift+O carries symbol navigation as spec'd.

Dressing honored: git letters, badge count, branch name, bell, new-file/more explorer buttons
(disabled), Run/Go roots disabled.

### §6 MVVM shape — BUILT (the track's view-first proof)

`CodeEditorWindow : Window` subclass builds and owns the shell (fluent `View.*`);
`EditorWorkspace` is plain non-visual state raising C# events (documents, dirty tracking,
analysis); providers are small pure classes — all unit-tested HWND-free, including the ENTIRE
window (constructed under the armed guard in `CodeEditorWindowTests`; teardown mirrors
`Window.DisposeContentTree`, which runs an in-tree `TeardownHook : Panel` that disposes the
workspace timer, the theme popover, and `ThemeSettings`). No `DarkraiseScreen`, no ViewLocator.
AOT-safe: no reflection; providers registered explicitly.

### §7 Theming — BUILT

`SyntaxTheme` left null; both themes captured and correct (the light palette is the code.md
per-mode table; verified live via the rail ThemeSettings popover AND View→Toggle Theme).
Editor on `SurfaceSunken`, tab strip/status bar on `SurfaceHeader`, rail/explorer on
`SurfaceSidebar` — all stock. The only custom-painted brand elements are the shared `AppMark`
gradient tile and the rail count disc (both token-fed).

### §8 Gaps — as ruled

G1 minimap ships as the overview affordance (`ShowMinimap=true`, verified visible); G2 squiggle +
hover + status counts carry diagnostics (no gutter dot); G3 split-editor dropped,
`TabOverflowMode.Menu` set; G4 one signature, no pager.

## FW-3 verdict — REAL, fixed as `Menu.ShowChrome` (`8f6f046`)

The shipped `Menu` paints `SurfaceHeader` fill + a 1px bottom `BorderSubtle` border
(Menu.ComputeBoxStyle). Hosted in `WindowTitleBar.Content` this reads as a foreign slab: a pixel
histogram of the caption strip row (y=30, x=50..1140) showed **339 px of the darker SurfaceHeader
fill** against the Surface2 caption, ending abruptly after "Help". The clash is the FILL, not just
the separator the shared doc anticipated — so the fix is one chrome flag rather than a
separator-only flag: **`Menu.ShowChrome` (default true)** suppresses both; `false` yields a
transparent strip (post-fix histogram: the row is a single uniform caption color). Standalone
menu bars are untouched (3 tests: standalone recipe pinned, chromeless pinned, cache invalidation
pinned). The two remaining menu-title-bar apps (Data manager; darkfoto as an external consumer)
should set `ShowChrome = false` on title-bar-hosted menus.

## StatusBarPanel center-dock disposition — NOT consumed, named onward

The editor's status bar is leading (branch · problems · analysis cell) + trailing (mono Ln/Col ·
Spaces · UTF-8 · CRLF · C# · bell) — the VS-Code left/right convention; nothing sits center. Per
the brief's instruction the buggy zone is untouched: `StatusBarPanel.Build`'s `center` parameter
is still docked `DockPosition.Right`
(`samples/Darkraise.Win32UIShowcase/Shared/StatusBarPanel.cs:33`). **Three stages have now
declined it; if Stage 4 doesn't consume center either, the track gate should fix-or-delete the
parameter.**

## Framework changes this stage (all with tests; three found by RUNNING the app)

1. **`CodeDisplay.ShowFindBar(string query)`** (`9fb9acc`, 3 tests, TDD RED first): seeds the find
   field and runs the search exactly once. Two constraints pinned: `TextBox.Text`'s setter raises
   no `TextChanged` (the field write alone leaves the search empty), and the search must not run
   twice (the first run parks the caret at match 1's end; a second `Find` would advance to
   match 2).
2. **`Menu.ShowChrome`** (`8f6f046`, 3 tests) — the FW-3 fix above.
3. **Find-bar click focus** (`4081658`, 2 tests): the bar lives OUTSIDE the window's control tree
   (OwnerWindow-only hosting), so `InputRouter`'s click focus always landed on the editor — typing
   after clicking the find/replace field went into the DOCUMENT (observed live: the replacement
   string typed into the code). The bar's manual mouse dispatch now redirects
   `InputRouter.SetFocus` to the hit focusable (the `Popover.FocusChild` precedent). Tested
   HWND-free with a REAL router via `Window.SetInputRouterForTest`.
4. **Middle-button routing** (`369f7ad`): the Window WndProc dispatched only left/right buttons —
   `WM_MBUTTONDOWN/UP` never reached `InputRouter`, so `TabControl.CloseOnMiddleClick` was dead
   under every live window while its unit tests stayed green (they invoke `OnMouseDown` directly —
   a structural blind spot of the zero-HWND suite policy, same class as the Popover reopen gap).
   No new suite test CAN pin the WndProc case itself; verified live (title-stamp diagnostic proved
   message arrival, then close observed working; diagnostic removed). Candidate for a GUI-harness
   check.
5. **Scaffold** (`289cdae` + `936a33b`): refreshable `DirtyTabHeader` (above);
   `ShowcaseWindows.Open` icon parameter; `ShowcaseAppDescriptor.CaptureSettleMs` (default 400,
   harness reads it per target; code editor sets 4800 so captures outlast the analysis spinner —
   the harness previously had NO wait seam and would have captured mid-spinner); header hit
   pass-through — a `HeaderTemplate` control is a CHILD of the tab strip and the deepest
   hit-visible control wins, so an opaque header swallowed activation/middle-close/reorder
   (observed live); the header root now opts out of hit-testing (`HitTestEngine` skips the node
   but still descends, so the close button stays hittable).

## Runtime observations (Win32 click/keyboard driver against the built exe; screenshots retained in the session scratchpad)

- **Boot (dark)**: menu title bar, rail with count disc "3", tree with M/U/M marks and
  CodeEditor.cs selected, 4 tabs (2 dirty dots, 2 close buttons), breadcrumbs
  "Darkraise.Win32UI.Controls › CodeEditor › OnKeyDown", lens "3 references · 2 tests", fold
  chevrons, minimap, spinner cell "Running code analysis…" with "⊗ 0 ⚠ 0" and change-gutter bar
  at line 33 but NO squiggle — then, ~4s later, the spinner cell gone, "⊗ 1 ⚠ 2", squiggle at
  `evt` — the causality demo as spec'd.
- **Completion capture**: typing `e.Ke` at line 41 opened the popup — 5 members with type Details
  on top, doc-words below; "Ln 41, Col 5" live. **Signature capture**: `Complete(` popup with the
  first parameter highlighted.
- **Find**: Ctrl+F → "session", "1 of 2", both matches highlighted; F3 wrap-cycles; replace row →
  "meeting" replaced the current match, counter "1 of 1", change gutter lit the line.
- **Tabs**: click-switch (CompletionSession.cs shows its 2 warning squiggles + its own change
  gutter), middle-close, drag-reorder (CodeEditor.cs dragged past CompletionSession.cs) — all
  after the two input fixes.
- **Save**: Ctrl+S swapped the dirty dot for the close button live and cleared the change gutter.
- **Rail**: Search shows its empty-state pane, marker moves; Settings opens ThemeSettings; Light
  mode clicked INSIDE the popover re-themed the whole window live (menu strip inherits the light
  caption — the FW-3 fix holds in both themes; light SyntaxTokens palette correct).
- **Multi-window**: re-clicking the launcher card activates the SAME HWND (foreground-handle
  identity verified); closing the editor leaves the launcher alive; reopening builds a fresh
  window (new HWND, pristine seeded state, spinner running again) in the still-light process
  theme — shared-doc §1.5 semantics observed.
- **Captures (harness, `DRUI_CAPTURE_DIR`)**: exit 0; 10 PNGs + manifest; `code-editor_dark.png` /
  `code-editor_light.png` both show the SETTLED editor (spinner reaped, counts published) —
  `CaptureSettleMs` worked in both mode passes.
- **NativeAOT**: `dotnet publish -c Release -r win-x64` → 7.9 MB native exe, booted live, opened
  the full editor (diagnostics, inlays, lens all rendering). Only the pre-existing IL2026 pair
  (bootstrap reflection — tracked for the track gate).

## Verification summary

| Check | Result |
|---|---|
| Suite before | 6,488 passed / 1 skipped / 0 failed (verified at `559bad8`) |
| Suite after | **6,553 passed / 1 skipped / 0 failed** — +65: 3 ShowFindBar(query), 2 find-bar click-focus, 3 Menu.ShowChrome, 8 DirtyTabHeader (incl. hit pass-through), 12 seed pins, 13 providers, 9 workspace, 4 EditorCodeDisplay auto-trigger, 6 CodeEditorWindow (full shell HWND-free under the armed guard), 2 roster/settle pins, 3 replaced-1:1 adjustments |
| Full solution build | Build succeeded; DRUI020 silent |
| csharpier check | clean (1,982 files) |
| AOT publish (Release win-x64) | succeeded; 7.9 MB exe boots and runs the app |
| Capture harness | exit 0; 10 PNGs + manifest; editor settled in both themes |

## Named deferrals

1. **StatusBarPanel center dock** — still `DockPosition.Right`; not consumed here (disposition
   above). Falls to Stage 4 or the track gate.
2. **WM_MBUTTON WndProc dispatch has no suite pin** — the routing case is live-verified only
   (structurally untestable under the zero-HWND policy). Candidate for a
   `Win32UIGuiVerify` check at the track gate.
3. **Fold keyboard shortcut** — CodeDisplay has none (`FoldAll/UnfoldAll/ToggleFold` are public
   API + gutter only); a `Ctrl+Shift+[`/`]` binding is a small framework follow-up if wanted.
4. **Breadcrumb crumb click** — paint-only in CodeDisplay; a crumb-click symbol dropdown is a
   framework follow-up (the spec assumed it exists).
5. **Column-precise caret placement** — no public API (only `GoToLine`'s first-non-whitespace);
   would let the boot state match the mockup's "Col 30".
6. **Signature-help pager, minimap ticks, diagnostic gutter dot, TabControl.TrailingContent** —
   unchanged spec gaps G1–G4, still on the shared-doc backlog.
7. **AOT IL2026 bootstrap warnings** — pre-existing pair, scheduled for the track gate (Stage 0
   deferral #5, unchanged).
8. **Toast/`ComboBox.LeadingIcon`/`Popover.Text` wrap** — prior stages' backlog items, untouched.

## Resume notes (track pauses after this stage per user directive)

- Stage 4 (Data manager) is next; its brief should inherit: the FW-3 outcome (`Menu.ShowChrome =
  false` for its title-bar menu), deferral #1 (center dock — fix or consume), and the
  `DirtyTabHeader`/`CaptureSettleMs`/`Open(icon)` scaffold seams landed here.
- Baseline for the next stage: this report's commit; suite 6,553 / 1 / 0.
- The 39 interaction screenshots + the 10 harness captures live in the session scratchpad
  (`…\scratchpad\` and `…\scratchpad\captures\`) — session-local, not committed; the harness set
  is reproducible via `DRUI_CAPTURE_DIR`.

## Process hygiene

All driven app instances killed by PID (six across the session — each rebuild cycle stopped its
instance first); `dotnet build-server shutdown` run; verified no `Darkraise.Win32UIShowcase.exe`,
`testhost`, or `vstest.console` processes remain.
