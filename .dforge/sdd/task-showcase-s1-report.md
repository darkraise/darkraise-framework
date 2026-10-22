# Stage 1 report — Settings showcase app ("Halcyon")

Date: 2026-07-17 · Branch: `feat/win32ui-framework` · Commit range: `9e74754..966b7a9`
(4 commits: `a2eb744` WM_CHAR swallow fix, `4839e32` scaffold seams, `a1c1ff4` the app,
`966b7a9` tests). Commits are local-only, not pushed.

## Baseline

Verified at `b7c96b6` before any change: **6,389 passed / 1 skipped / 0 failed** (as briefed).
Tree was clean; the controller's `0167bb3`/`9e74754` ledger commits landed on top mid-stage
(docs only, no conflicts).

## Spec section by section

### §2 Anatomy — BUILT

980×764 min 800×600, custom chrome via the framework `ITitleBarProvider` seam (now honored by
`ShowcaseWindows.OpenScreen` — see deviations), `WindowTitleBar` with a 16px `AppMark` "H" in the
Icon slot and the painted title "Halcyon — Settings". DockPanel: 24px status bar bottom, Sidebar
(232, no collapse toggle) left, `SurfaceBase` scroll fill hosting Center → 640px-max column
(Padding 24/24/24/40, gap `StackGap.Lg`): Warning banner, page head, General(4 rows),
Appearance(3, first stacked), Notifications(3, second stacked), Keyboard shortcuts(2×3 + header
action), Danger zone(Destructive border, 2 rows). `SettingRow` app-local helper: DockPanel info
block (Body/600 + Small muted) + right control cluster, 12px vertical margins, framework
`Divider` between rows; `Stacked` overload for the theme grid and checkbox group.

**Deviations (evidence-based):**
- Title renders as one caption string — `WindowTitleBar.Title` paints in a single caption color
  (WindowTitleBar.cs:225); no per-run muting. The spec's own "painted title string" note
  anticipated this.
- Status bar is 24px `CellSm` (shared doc ruling #3 overrides the spec's 28px), via
  `StatusBarPanel`. The spec's "two labels · spacer · check+label" maps onto the helper's
  leading/trailing zones; the buggy center zone is NOT used (see open items).
- Row dividers are framework `Divider` controls between rows rather than per-row bottom borders
  (identical visual, live-token-safe).

### §3 Control inventory — BUILT, four line-items adapted

All rows use the mapped stock controls (ToggleSwitch/ComboBox/Slider/CheckBox/Kbd/Button/
Avatar/Badge/Banner/Card/AlertDialog/Toast/Tooltip/AdornedInput + `SidebarItem.Trailing` badge
"3" — FW-2 consumed; `Label.Mono` on the scale value and last-saved cell — FW-1 consumed).
- ComboBox leading glyphs: omitted (spec's own §8.2 ruling).
- Path input: `AdornedInput` (readonly inner TextBox, FolderOpen prefix, width 196) — the spec's
  second option; the mono face was dropped with it (TextBox has no mono option).
- Tooltip 208px wrap: `Popover.Text` renders a single line, so the tooltip hosts a wrapping
  `Label` with `MaxWidth = 208` as `Content` instead.
- Custom swatch popover opens `BottomEnd`, not BottomStart — observed live hanging past the
  window's right edge from the right-most slot (comment in AccentSwatchRow.cs).

### §4 Data model + seed — BUILT exactly

`SettingsModel` with `CreateDefaults(ThemeMode)` (saved column; ThemeMode from
`ThemeManager.Mode` at open) and `SeedCurrent` (the four deltas). Boots at "4 settings changed".
Language list mirrors `Darkraise.Translation.Languages`; quiet-hours options, fixed shortcut
list (Global: Ctrl+K/Ctrl+Shift+P/Ctrl+B; Editor: F2/Alt+Shift+F/F11), and the status-bar
constants are statics on the model.

### §5 Interactions — ALL must-work items observed live (see Runtime observations)

Static dressing honored: search doesn't filter, chords aren't editable, scale is model-only,
footer/badge/status identities fixed, language/quiet-hours model-only, maximize is plain reflow.

### §6 MVVM — BUILT (the track's first OpenScreen proof)

`SettingsViewModel : DarkraiseScreen`, `[ViewModel(ServiceLifetime.Singleton)]` (bare
`[ViewModel]` doesn't compile — the attribute requires a lifetime; singleton so relaunch keeps
edits, verified live across close/reopen). `SettingsView : ViewBase<SettingsViewModel>` under
the `.ViewModels`→`.Views` convention, resolved via `ShowcaseWindows.OpenScreen` from
`DarkraiseApplication.Current.Container`. Bindings: builder `.Bind` on toggles/checkboxes/
slider, `BindText` on labels, `BindVisibility` + text bind on the banner, generic `Bind` for
combo/path/tile-grid/swatch-row sync; ComboBox via `SelectionChanged` (no Bind helper — as
spec'd). Buttons use `ButtonBuilder.Command(vm.XCommand)` — real ICommand consumption.

**Deviations:**
- `OnCleanup` is unreachable in this hosting idiom (`IView` is internal and only NavigationHost
  invokes it; `Window.DisposeContentTree` is the sanctioned teardown — Window.cs:644 names
  ThemeManager subscriptions explicitly). App-local controls therefore unsubscribe in
  `Control.OnDisposing`, and view-supplied VM seams are assignments (`ToastPresenter`,
  `FolderPicker`) that a rebuilt view replaces instead of event subscriptions that would leak
  across reopens of the singleton VM.
- Added beyond spec: the VM resyncs `ThemeMode` from `ThemeManager.TokensChanged` — observed
  live that the launcher's theme toggle otherwise desyncs the tiles and dirty count.

### §7 Theming — BUILT

Fixed per-mode preview palettes (sanctioned literals, commented as spec §7); live
`Tokens.Primary` chip + rail dot (observed following the Blue accent live). Swatches resolve
`AccentColor.GetBaseColor(preset, ThemeManager.Theme)` at paint and the row repaints on
`TokensChanged` (unsubscribed in `OnDisposing`, covered by a test). Cross-window re-theme
demonstrated in both directions (tiles → launcher; launcher toggle → settings).

### §8 Gaps — as ruled

8.1 `ThemeModeTile` and 8.4 `AccentSwatchRow` built app-local (both Panel-based — see findings);
8.2 combo icons omitted; 8.3 superseded by FW-2 `SidebarItem.Trailing` (consumed); 8.5 scale is
model-only; 8.6 app mark uses the shared gradient `AppMark` (ruling #4).

## Runtime observations (driven via a Win32 click/keyboard driver; screenshots retained in the session scratchpad)

Dark theme boot: banner "4 settings changed", all seeded control states correct, General active.
- **Theme tiles (hero):** clicking Light re-themed the entire window live — title bar, sidebar,
  cards, status bar — and moved the marker (border + SelectionFill + check + bold label).
- **Accent swatches:** Blue retinted every Primary surface including the tile previews' chips;
  ring moved. Custom slot (dotted outline + plus) opened the ColorPicker popover (hex seeded
  #E11D48), Apply closed it and re-accented the app rose; the slot then painted the color disc.
- **Dirty tracking:** every toggle/checkbox/combo/slider/tile/swatch change recomputed the live
  count (4 → 5 on theme change; singular "1 setting changed" grammar verified in tests).
  Banner show/hide reflows the column.
- **Discard** reverted all deltas including theme/accent and hid the banner. **Save** committed,
  showed the Success toast "Settings saved", set "Last saved just now" (mono cell), hid the
  banner. **Reset all** from Light restored Dark + Teal + defaults.
- **Sidebar nav:** each item eased the scroll to its card (app-local 240ms ease-out driver —
  `ScrollViewer.ScrollTo` snaps and the wheel path's SmoothScroller is internal) and moved the
  active marker; General targets the very top so the banner/head stay visible.
- **Quiet-hours combo** opened/selected/updated the model; **help tooltip** opened to the right
  on hover with 208px wrap.
- **"/" hotkey** focuses the search box; after the framework fix the slash no longer types into
  it; typing works (dressing). **Ctrl-free key caveat:** the guard skips when the search box
  already has focus so '/' remains typeable there.
- **Danger zone:** both AlertDialogs render with consequence copy and verb buttons (Warning
  "Clear cache" / Destructive "Reset all settings"); confirms fired the commands ("Cache
  cleared" toast; reset observed).
- **Choose folder…** opened the framework folder dialog (initial dir fallback for the fictional
  seed path); selecting a folder wrote the path row through the async delegate (off-UI-thread
  resume marshaled by the binding).
- **Window shell:** minimize/maximize/close via real caption buttons; maximized keeps the 640px
  column centered; re-launch activates the existing window (same HWND observed); closing
  returns to a live launcher; reopening builds a fresh window over the singleton VM with edits
  intact and a clean view state.
- **Both-theme captures** (final binary, Stage-0 harness): `settings_dark.png` /
  `settings_light.png` + manifest — light capture shows the light title bar, tile marker, and
  status-bar divider. Popover-open capture taken in the live session (35_custom_popover_end).
- **NativeAOT:** `dotnet publish -c Release -r win-x64` → zero IL warnings, ~6 MB native exe;
  the published exe was booted and opened the full Settings screen with working bindings.

## Findings & fixes beyond the spec (all verified live)

1. **Framework — `PreviewKeyDown` char leak (fixed, `a2eb744`):** a handled preview key still
   let its `TranslateMessage`-queued WM_CHAR through; `CharSwallowLatch` pairs and drops it
   (4 tests). First consumer to hit it: the '/' hotkey.
2. **Scaffold — `ToolbarSeparator` was invisible (fixed, `4839e32`):** a raw `Control`'s
   `ComputeBoxStyle` never reaches the renderer (`UsesBoxModel` is internal and off), so the
   Background-only hairline never painted — since Stage 0. Now painted as content.
3. **Same root cause in my first tile/swatch drafts:** rebased `ThemeModeTile`/`Swatch` onto
   `Panel` (the `SidebarItem`/`ThemeAccentSwatch` idiom) so selection fill, hover steps, and
   focus rings actually apply. Important pattern note for later stages: app-local custom
   controls with box styles must derive from `Panel`, not `Control`.
4. **Scaffold — `CardHead` title was Small/12 (fixed):** spec and design canon say
   Emphasis 14/600.

## Stage 0 review findings routed to me

1. **StatusBarPanel center-dock bug — left as-is, still open for Stage 2.** My status bar needs
   no center cell (leading pair + trailing cell), so per the controller's instruction the buggy
   `DockPosition.Right` center zone is untouched and inherited by Stage 2.
2. **Shared-scaffold coverage — added** (16 tests in `ShowcaseSharedPiecesTests`): status-bar
   recipe/cells/divider, KbdChord composition, FocusHotkey chord matching + already-focused
   guard, AppMark measure, PlaceholderPane composition, CardHead, ToolbarSeparator,
   `ShowcaseWindows.Get`/`CloseAll` null-safety. **Named uncovered:** `OpenScreen`/`Open`
   activation bookkeeping and the capture harness need real HWNDs — runtime-verified instead
   (activation observed by HWND identity through the real click path); `DirtyTabHeader`
   remains uncovered (no consumer until Stage 3, factory needs a `TabItem` fixture).

## Verification summary

| Check | Result |
|---|---|
| Suite before | 6,389 passed / 1 skipped / 0 failed |
| Suite after | **6,430 passed / 1 skipped / 0 failed** (+41: 15 SettingsViewModel, 6 composites, 16 shared scaffold, 4 CharSwallowLatch) |
| Full solution build | Build succeeded, DRUI020 silent |
| csharpier check | clean (1,955 files) |
| AOT publish (Release win-x64) | succeeded, 0 IL warnings, published exe boots and runs the app |

## Named deferrals

1. **StatusBarPanel center zone** — still docked right; fix falls to the first center-cell
   consumer (Stage 2 dashboard).
2. **`Popover.Text` wrap width** — no wrap-width knob; consumers needing wrapped tooltips must
   supply a width-capped label as `Content` (framework follow-up candidate alongside the
   backlog's `ComboBox.LeadingIcon`).
3. **External ACCENT resync** — the VM resyncs theme *mode* only; no public seam exposes
   whether a custom accent is active, and no other showcase window mutates accents today.
4. **`DirtyTabHeader` tests** — with its first consumer (Stage 3).
5. **Smooth scroll-to-offset** — implemented app-locally (timer + `ScrollTo`); if Stage 2+ needs
   it too, promote an eased `ScrollViewer.ScrollTo(y, animate)` to the framework.

## Process hygiene

`dotnet build-server shutdown` run at session end; all driven app instances killed by PID
(two early leaked driver instances were found and killed mid-session); no test hosts or
watchers left running.

## Fix round (2026-07-17, review findings A1–A4)

Commits `81d8bac` (behavior, A3+A4) + `c695e3f` (test teeth, A1+A2) on top of `68c8c21`; this
report update rides a docs commit. Work was done in an isolated worktree pinned at `68c8c21`
because the concurrent Stage 2 held uncommitted edits in the shared tree; all counts below are
from that worktree. Baseline verified there: **6,441 passed / 1 skipped / 0 failed** (the
briefed 6,430 was at `baa4192`; two framework commits since — `ceb64e0`, `68c8c21` — added 11).

- **A1 (vacuous swatch dispose test) — FIXED.** `AccentSwatchRow` gained an internal
  TokensChanged invocation counter (`TokensChangedRepaintsForTests`); the dispose test now pins
  the count frozen after `Dispose()`. Teeth proven by revert-and-rerun: with the
  `TokensChanged -=` line removed the test FAILS (expected 1, actual 3); restored, it passes.
  The unsubscribe code itself was already correct — only the test changed. The §7 claim
  "covered by a test" is now true.
- **A2 (measure-only separator test) — FIXED.** New
  `ToolbarSeparator_PaintsItsHairlineAsContent` renders through `VisualTreeRenderer` into
  `RecordingDrawingContext` and asserts the single `FillRectangle` (BorderSubtle, 1×N). Teeth
  proven: with `OnPaintContent` emptied (the pre-fix invisible separator) the new test FAILS
  ("collection did not contain any matching items") while the old measure-only test still
  passes — exactly the reviewer's gap. `ToolbarSeparator.cs` itself is unchanged.
- **A3 (VM theme-hook leak) — FIXED.** The `TokensChanged` subscription moved from the
  constructor to the `DarkraiseScreen` lifecycle: `OnActivatedAsync` resyncs the mode then
  subscribes; `OnDeactivatedAsync` detaches (the `DeactivateAsync(close: true)` idiom
  `DialogService` already uses). The view wires the close path: a `TeardownPanel` in the
  content tree deactivates the screen on disposal — content-tree disposal is the one
  deterministic close signal in this hosting idiom (no public window-closed event;
  `Window.DisposeContentTree` runs it on WM_DESTROY). Bare `new SettingsViewModel()` no longer
  subscribes at all, so the ~15 VM tests stopped leaking wholesale; tests needing the live hook
  activate/deactivate explicitly. RED evidence:
  `Deactivate_DetachesTheThemeHook_SoExternalChangesNoLongerReachIt` and
  `TreeDisposal_DeactivatesTheScreen_DetachingItsThemeHook` both FAILED pre-fix.
  `Reactivation_ResyncsAModeChangeMissedWhileDeactivated` pins that reopening after an
  external mode change still resyncs (green before and after — behavior preservation).
- **A4 (scroll-timer teardown) — FIXED.** `CancelScrollAnimation()` (dispose + null) runs from
  the same view teardown; the next-tick self-clean guard remains only for a callback already in
  flight. RED evidence: `TreeDisposal_DisposesTheScrollAnimationTimer` FAILED pre-fix.

Suite after: **6,446 passed / 1 skipped / 0 failed** (+5: separator paint, VM deactivate pin,
VM reactivation-resync pin, view-teardown deactivation, view-teardown timer; the A1 rewrite and
the lifecycle-aware `ExternalThemeChange` update replace existing tests 1:1). Notable side
fact: the two view tests construct the entire `SettingsView` tree with the armed HWND guard
active — the full view builds HWND-free. csharpier run on all touched files; commits
local-only; build servers shut down.
