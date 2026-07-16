# Task 8.6c report — demo the shipped-but-undemoed APIs

**Date:** 2026-07-16 · **Branch:** `feat/win32ui-framework` · **Commit range:** `ea7e5cd..c4d3006`
(11 commits on top of baseline `d201f23`, local only, not pushed)

| Commit | Item |
|---|---|
| `ea7e5cd` | T1-1 ImageView page + T2-13 reduced-motion observe section + 8.6b deferral (incidental icon sizes) |
| `da07e05` | T1-2 Button busy row + T2-6 Toggle icon-only (with tooltips) |
| `db118de` | T1-3 TextBox busy, InputOTP invalid/busy + T2-8 PasswordInput revealed |
| `b6f64b0` | T1-4 selection invalid/busy (CheckBox, RadioGroup, ComboBox, MultiSelect, ListBox) |
| `d2ab51d` | T1-5 DataGrid + Chart busy (live ToggleSwitch each) |
| `25b5ca1` | T2-7 disabled RatingGroup tile |
| `425463e` | T2-9 Culture sections for DatePicker + Calendar |
| `adbdd44` | T2-11 CodeDisplay Compact (12px) + focus-visible ring section |
| `b55d46e` | T2-12 TintedCaption pair + WindowTitleBar Content slot |
| `bd48865` | T2-10 StatusBar pattern page |
| `c4d3006` | copy fix caught by the visual pass (StatusBar interactive-cell claim) |

## 1. Suite counts + DRUI020 (all from "Build succeeded" runs)

| Metric | Baseline `d201f23` | Final `c4d3006` |
|---|---|---|
| Suite | 6,364 passed / 1 skipped / 0 failed (verified myself before any edit) | **6,364 passed / 1 skipped / 0 failed** |
| DRUI020 | 400 (pin) | **800 raw ÷ 2 = 400 — unchanged, at the pin** |

DRUI020 from `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj -t:Rebuild -m:4` ("Build
succeeded", logger double-emit halved). Samples verified: a demo-project `-t:Rebuild` shows the same
800, and **all 800 attribute to `Darkraise.Win32UI.csproj`** — zero from the demo project itself.
No tests were added (demo-only changes); no test pinned any demo content. Suite runs used the capped
runsettings. `dotnet build-server shutdown` run; no stray testhost/vstest/demo processes.

## 2. Per item — landed / deferred

### Tier 1 (all landed)

1. **ImageView page** — LANDED (`MediaDemos.cs`, new `ImageView` entry). Five sections:
   transparency over the checkerboard (programmatic premultiplied-BGRA test image — no asset
   shipped), interactive zoom/pan (ZoomBy/ResetView buttons + live zoom status), AlphaOnly pair,
   aspect-derived sizing (Width-only / Height-only), ShowCheckerboard=false opaque gradient.
   `LoadFile` is taught in the first snippet (GDI+ formats named); live tiles use `SetImage` so the
   page is self-contained.
2. **Button busy row** — LANDED (`ButtonsDemos.cs`, "Busy" section after "Disabled", 4 variants).
   Snippet states the shipped contract: held width (Text stays set), input ignored, no dim.
3. **TextBox + InputOTP busy/invalid** — LANDED (`TextInputDemos.cs`). TextBox "Busy (async
   validation)" (spinner in the suffix slot, clear button hides, typing enabled); InputOTP
   "Invalid (rejected code)" (destructive slot borders, cleared value) and "Busy (verifying)"
   (filled digits, slots at rest, spinner + default `BusyText`).
4. **Selection invalid/busy** — LANDED (`SelectionDemos.cs`). The S-18 set is **not** the brief's
   guess (see §5.1): CheckBox (Invalid + Busy), RadioGroup (Invalid only — interactive, clears on
   select), ComboBox (Invalid + Busy), MultiSelect (Invalid + Busy), ListBox (Invalid + Busy).
5. **DataGrid + Chart busy** — LANDED (`DataDemos.cs`). Each page gets a Busy section with a live
   `ToggleSwitch` driving `IsBusy` (matching the page's existing runtime-toggle idiom) so skeleton
   pulse, input suppression, and recovery to data are all observable.

### Tier 2 (all landed; residual halves named in §4)

6. **Toggle icon-only** — LANDED, placed right after "States" as the primary use; each toggle
   carries the spec-required constant tooltip (also the page's first tooltips).
7. **Disabled RatingGroup** — LANDED (third tile in RangeDemos "States"; renders visibly dimmed).
8. **PasswordInput revealed** — LANDED ("Revealed" section, Masked/Revealed pair; eye icon flips
   to the slashed variant).
9. **Calendar/DatePicker culture** — LANDED. Calendar: fr-FR + de-DE tiles paired with
   `FirstDayOfWeek = Monday` (the snippet says why: Culture localizes names but does not move the
   week start). DatePicker: de-DE tile; the snippet states Culture reaches only the calendar
   popover while the field pattern stays with `DisplayFormat`/`Format` (verified in src —
   `DatePicker.cs:119` forwards to `_calendar` only).
10. **StatusBar pattern** — LANDED (`StatusDemos.cs`, new `StatusBar` entry). Read-only /
    interactive / progress-bearing bars inside a bordered mock-window frame, composed exactly like
    the framework's own `FileBrowserView` strip (24px Panel, SurfaceHeader, top hairline via
    `BorderThickness(0,1,0,0)`, DockLayout with right-docked cell row).
11. **CodeDisplay Compact + focus ring** — LANDED. Compact 12px tile in "Options"; a dedicated
    keyboard-focus section with a bordered editable CodeDisplay (heading tells the user to Tab in;
    snippet documents that `IsFocusVisible` is keyboard-only and full-bleed editors signal via
    caret + current-line band).
12. **TintedCaption + WindowTitleBar Content slot** — LANDED (`WindowDialogDemos.cs`). An
    untinted-vs-tinted destructive pair (snippet quotes the modals.md opt-in rule), and a dialog
    whose caption hosts a right-docked "Search settings" TextBox via `dialog.TitleBar!.Content`.
13. **Reduced motion** — LANDED as observe-only (the brief's caveat was right that the toggle seam
    is internal, but an observing demo IS possible): the Animate page gains a status section
    subscribed to `MotionSettings.Changed`, and the copy documents the verified mechanism —
    `Window` re-reads MotionSettings on `WM_SETTINGCHANGE` (`Window.cs:978-983`), Spin keeps
    running under reduced motion while Pulse/Bounce/Ping freeze (`Animate.cs:29-31`).

### 8.6b hand-off

- **MediaDemos incidental icon sizes** — DONE (`ea7e5cd`). All 24/26/28/30 sites normalized to the
  sanctioned set: Animate children 28→16 (media-motion "typically a 16px Icon", live + snippet),
  Icon Colors row 28→32 (snippet + live), icon-browser cells 26→32, QrCode center Heart/Shield
  26→32 and card Link 30→32, Transition card glyph 24→20. `rg 'IconSize = (24|26|28|30)\b'` over
  MediaDemos → 0.

## 3. Runtime observations per touched page

Method: full 103-page capture walk, dark + light (208 PNGs + manifest, 0 errors), then three
scrolled passes (offsets 1300 / 2600 / bottom) over the touched long pages. Two temporary,
**uncommitted** verification knobs were used and reverted afterward (window-size env override in
`App.cs`, a ScrollViewer-offset env override in `CaptureHarness.cs`); the tree is clean at
`c4d3006`. Note: the requested 1600×2400 window was clamped by the OS to a 1584×1452 client —
that is why the scrolled passes exist.

- **ImageView (dark + light)**: all five sections render; checkerboard adapts to theme tokens;
  AlphaOnly shows white-on-black grayscale; aspect-derived tiles measure correctly (200→150,
  120→160); gradient tile has no checkerboard. No clipping, all labels fit.
- **Button (dark + light)**: Busy row shows 4 spinners at per-label held widths; on-color spinner
  legible on Primary/Destructive in both themes.
- **Toggle (dark)**: icon-only row renders as squares — checked Bold = solid Primary + on-color
  glyph, unchecked = muted glyphs. (Tooltips are hover-only; not capturable.)
- **TextBox (dark + light)**: Busy tile shows the suffix spinner with the clear button hidden.
  **Pre-existing finding:** the "States" row (5 × 240px tiles, non-wrapping) overflows the content
  column and clips the Error tile at 1584px window width — present before this task; my Busy row
  is a separate section and unaffected. Same pattern on PasswordInput's 4 × 280px States row.
- **PasswordInput (dark)**: Masked vs Revealed pair correct; revealed field shows plain text and
  the slashed-eye icon.
- **InputOTP (dark)**: Invalid = all six slots destructive-bordered and empty; Busy = "492817"
  filled, no active border, spinner + "Verifying…" line below.
- **CheckBox (dark + light)**: Invalid = destructive indicator stroke; Busy = spinner in the
  indicator footprint, label kept, no dim.
- **RadioGroup (dark)**: both unselected indicators destructive-stroked.
- **ComboBox (dark + light)**: Invalid = destructive 1px border; Busy = chevron replaced by
  spinner.
- **MultiSelect (dark)**: Invalid = destructive border on the empty trigger; Busy = chips kept,
  chevron replaced by spinner.
- **ListBox (dark + light)**: Invalid = destructive container border, rows intact; Busy = static
  skeleton bars in the same frame.
- **DataGrid (dark + light)**: Busy grid keeps the header, body = per-column skeleton bars; the
  ToggleSwitch is on and visibly wired.
- **Chart (dark + light)**: Busy chart shows gridlines + pulse blocks, legend hidden. (The
  Interactive chart above it captures mid-entrance-animation — pre-existing behavior.)
- **RatingGroup (dark)**: Disabled tile visibly dimmed next to Interactive/Read-only.
- **DatePicker (dark)**: Culture section renders; localization is popover-only and the label says
  so ("open the calendar to see localized names").
- **Calendar (dark)**: German tile fully verified — "März 2026", Mo–So headers, Monday start,
  selection on the 28th. The French tile happened to straddle two capture tiles; its week rows
  rendered at the bottom-pass top, and it shares the exact code path just verified — accepted by
  equivalence.
- **CodeDisplay (dark)**: Compact tile is visibly denser 12px mono; focus-ring section renders
  with its instructive heading. The ring itself is keyboard-interaction-time and cannot appear in
  a static capture.
- **WindowDialog (dark)**: both new trigger sections render. **Limitation** (same as 8.6b):
  dialog interiors open on click, which the headless walk cannot do — TintedCaption and the
  title-bar search field were verified in code; the Content-slot arrange path is the identical
  composition the app shell's own title bar runs live (Panel + DockLayout in
  `WindowTitleBar.Content`, `AppShellView.cs:66-79`). Covered by the user's standing manual pass.
- **Icon (dark)**: browser cells at 32px, Sizes row 16/20/32/48, Colors ramp at 32px, all intact.
- **QrCode (dark)**: center Heart/Shield/Link at 32px still leave scannable-looking patterns
  (ECC H sections unchanged).
- **Animate (dark)**: four 16px cells mid-animation (Spin rotated, Pulse dimmed, Bounce displaced,
  Ping ring); reduced-motion status reads "OS animation effects: on — every preset above is
  cycling." (this machine has animations on; the off-branch copy matches the verified
  `Animate.cs` behavior).
- **StatusBar (dark + light)**: three bars correct — hairline, SurfaceHeader fill, right-docked
  cells, vertically centered message, 120px determinate progress cell + "Indexing 3,204 files…".
  **Self-caught defect:** my first snippet claimed interactive cells "style identically to inert
  cells at rest"; the capture shows Ghost buttons a step brighter/bolder than muted labels. Fixed
  in `c4d3006` — the copy now names the deviation instead of asserting the spec's ideal.

## 4. Named deferrals

1. **StatusBar identical-at-rest interactive cells** — the pattern spec wants interactive cells
   indistinguishable from inert ones at rest (12px `ForegroundMuted`); the closest shipped
   primitive (Ghost Sm Button) renders a `Foreground`-weight label. Needs either a muted-label
   knob on Button or a status-cell primitive → 8.7 triage. The demo copy states this explicitly.
2. **StatusBar mono numeric cells** — window-shell.md wants Cascadia Mono for Ln/Col and zoom
   cells; `Label` has no font-family knob (only `Kbd` renders mono). Not expressible today; the
   demo makes no mono claim. Src gap → 8.7 triage.
3. **Reduced-motion in-app toggle** — the override seam (`AnimationsEnabledForTests`) is
   `internal`; per the brief's caveat the demo observes only. A public in-app override (if ever
   wanted) is src work.
4. **Dialog-interior visual pass** — TintedCaption fill and the title-bar search field render only
   inside opened dialogs; headless capture cannot click. Code-verified; user's manual feel pass.
5. **CodeDisplay focus ring visual confirmation** — keyboard-interaction-time by design
   (`IsFocusVisible`); the static demo cell cannot show it. Manual pass (Tab into the editor).
6. **Pre-existing States-row overflow** (TextBox 5×240px, PasswordInput 4×280px, non-wrapping
   `WrapRow`) — clips the Error tile at ≤1584px width; predates this task and is untouched by it.
   A future demo-layout pass should convert these to real wrapping rows.
7. **French Calendar tile pixel-level check** — verified by equivalence with the German tile (same
   code path, same section); its own header row fell between capture tiles.

## 5. Where the brief / sweep were wrong (evidence)

1. **Brief item 4: "the four S-18 controls … ComboBox/MultiSelect/CascadeSelect/DatePicker-class"**
   — wrong set. S-18 shipped `HasError`+`IsBusy` on **CheckBox, ComboBox, MultiSelect, ListBox**,
   plus `HasError`-only on **RadioGroup** (commit `413ae49` "CheckBox + RadioGroup invalid,
   CheckBox busy (S-18)"). CascadeSelect has neither; DatePicker's invalid is derived-only (its
   doc: no public HasError in the kept API). The sweep's "(RadioButton/SegmentedControl still lack
   both)" missed RadioGroup because it checked `RadioButton.cs` — RadioGroup's invalid row is now
   demoed too.
2. **8.6b deferral located the icon-size sites at "SignaturePad rows :254/:280/:308"** — those
   lines were the QrCode center icons (26/26/30); `BuildSignaturePad` contains no icons at all.
   Re-located by pattern and fixed at the real sites.
3. **My own first StatusBar snippet** asserted the spec's identical-at-rest cell styling, which
   the capture disproved for the Ghost-button composition (§3, fixed in `c4d3006`) — the "look at
   every page" rule caught a real copy defect again.
4. **Sweep §D "No Culture demo section"** framing implies DatePicker Culture behaves like
   DateInput's; it does not — `DatePicker.Culture` never re-derives the segment pattern, it only
   feeds the calendar popover. The demo copy was written to prevent that misreading.
