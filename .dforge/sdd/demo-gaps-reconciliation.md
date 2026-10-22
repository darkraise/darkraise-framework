# Task 8.6 demo-gap reconciliation

**Date:** 2026-07-16 · **Branch:** `feat/win32ui-framework` @ `f50421b` · **Method:** read-only; every gap re-located by pattern, never by the review's line numbers.

Source: the 12 (not 13) `### Demo/test gaps` sections in `docs/win32ui/reviews/2026-07-10-implementation-polish-review.md` (lines 584, 836, 1085, 1464, 1745, 2051, 2556, 2899, 3289, 3547, 3788, 4045 — Sections A–L; Section M has none). Test-only gaps are excluded by scope; compound bullets are decomposed into independently-verifiable rows.

**251 commits** have landed since the review was written. The list is roughly half stale.

## Status legend

| Bucket | Meaning |
|---|---|
| **PRESENT** | Demoed at HEAD (closed since the review — or never true) |
| **MISSING** | Genuinely absent AND actionable now (src API exists; demo work only) |
| **BLOCKED** | Absent, but the src feature still doesn't exist — the review knew this ("no demo can exist for…"). Not 8.6b work |
| **STALE** | Premise no longer applies |

---

## Section A — Theming/tokens

| Gap (short) | Source | True status | Evidence |
|---|---|---|---|
| No token-gallery page | §A :597 | **MISSING** — *already assigned* | No `TokenGalleryDemos.cs` at HEAD (`git log` has no such path). Being built by a concurrent agent → out of 8.6b scope. The review's parenthetical ("nor can one — the Tier-2 tokens are unimplemented") is **now obsolete**: `Theming/SurfaceStyleRecipe.cs:17-19` + `ThemeManager.cs:327-328` ship `SurfaceRaised`/`SurfaceOverlay`/`SurfaceSunken` |

## Section B — Actions (`Demos/ButtonsDemos.cs`)

| Gap (short) | Source | True status | Evidence |
|---|---|---|---|
| Button: no sm/md/lg sizes (A-7, "no API") | §B :839 | **PRESENT** | `ButtonsDemos.cs:64-86` "Sizes" + `SizesRows()` :309-389; `Controls/ButtonSize.cs:7-17`. Commit `1ea1818` "demo the Button size ramp (A-7)" |
| Button: no Busy/loading (A-13, "no API") | §B :839 | **MISSING** (API since landed) | `Button.IsBusy` exists — `Controls/Button.cs:153`. Whole file read: zero `IsBusy` in `ButtonsDemos.cs`. Shown only in context via `AlertDialog.IsBusy` (`ModalDemos.cs:388-417`) |
| Button: no min-width/64px case | §B :839 | **PRESENT** | `ButtonsDemos.cs:378-387` "Go" tile + snippet comment :80-82 ("2 x Cell (64px) minimum") |
| Button: no focus-visible walkthrough | §B :839 | **PRESENT** (walkthrough) — *ambiguous* | `KeyboardDemos.cs:83-120` `BuildActivation` (Button/Toggle/Switch/CheckBox), commit `2e94c53`. But `rg 'focus.?visible'` over `Demos/` → **0 hits**: no section *labels* the ring, though it exists (`Graphics/FocusRing.cs`) and is visible while tabbing |
| ButtonGroup: no disabled-segment case | §B :840 | **PRESENT** | `ButtonsDemos.cs:469-498` "Disabled segment". Commit `96c248f` |
| ButtonGroup: no sm/lg group | §B :840 | **MISSING** | `ButtonsDemos.cs:425-532` — 4 sections (Joined row/Icon-only toolbar/Disabled segment/Pager), none sets `Button.Size`. ButtonGroup has no own Size; segments accept `Button.Size` |
| ButtonGroup: no icon-only segments | §B :840 | **PRESENT** | `ButtonsDemos.cs:451-467` "Icon-only toolbar (Ghost)" (Bold/Italic/Underline); Copy/Cut/Paste is the "Joined row" :434-449 |
| Toggle: no icon-only Toggle | §B :841 | **MISSING** (API since landed) | `Toggle.Icon` — `Controls/Toggle.cs:44`, doc: *"With no Text the toggle renders as a square icon button"*. Demo's "Formatting bar" :568-583 uses `Text = "B"/"I"/"U"`; zero `new Toggle { Icon =` in `Demos/` |
| Toggle: no tooltips anywhere | §B :841 | **MISSING** | `rg Tooltip ButtonsDemos.cs` → 0 hits |
| Toggle: "States" labels states not the property | §B :841 | **MISSING** (nit) | `ButtonsDemos.cs:538-547` still `Text = "Off"` / `Text = "On"` |
| ToggleSwitch: no async-apply/revert row | §B :842 | **MISSING** | `ButtonsDemos.cs:645-712` = States/Disabled/With label/In context only |
| Swap: no CellSm/toolbar-size; manual 40×40 (A-29) | §B :843 | **MISSING** — premise half-obsolete | All 6 Swap sites still 40×40 or 100×32 (:754, :783, :805, :813, :838, :932); `Tokens.CellSm` exists (`ThemeTokens.cs:198`). **A-29 is fixed**: Swap auto-sizes now (`Controls/Swap.cs:193-209`), so the manual 40×40 is a demo leftover, not a framework limit |

## Section C — Text input (`Demos/TextInputDemos.cs`)

| Gap (short) | Source | True status | Evidence |
|---|---|---|---|
| InputGroup footer: 32px ghosts + `Height=44/40` + banned `SubmitOnEnter` | §C :1088 | **MISSING** (unchanged) | 32px: :687-688, :695-696. Literal footers: :726 (`Height = 44`), :784 (`Height = 40`). `SubmitOnEnter = true`: :673 live, :649 snippet. Src never removed the mapping either — `TextBox.cs:280`, `InputGroupBuilder.cs:55` |
| No focus-visible/keyboard walkthrough in the category | §C :1089 | **SPLIT** | *Keyboard* → **PRESENT**: `KeyboardDemos.cs:464-482` "Text fields — Tab moves focus OUT" (`2e94c53`). *Focus-visible* → **MISSING**: 0 hits in either file; behavior exists (`TextBox.cs:647-648`, destructive-tinted on `HasError`) |
| No busy/spinner state on any control | §C :1090 | **MISSING** (API since landed) | `TextBox.IsBusy` — `TextBox.cs:299`, commit `01bcf42` **2026-07-15**. `InputOTP.IsBusy` :109 + `BusyText` :127. Zero `busy|spinner` (case-insensitive) in `TextInputDemos.cs` |
| No NumberInput invalid or Plain | §C :1090 | **PRESENT** | `TextInputDemos.cs:958` "Interaction": Invalid :976-984 (`HasError`), Plain :985-993 (`ShowStepper = false`). `NumberInput.cs:96,:112-115` (doc calls it "the contract's Plain variant"). Commit `7e0bd05` |
| No PasswordInput reveal / caps-lock / strength | §C :1090 | **SPLIT** | *Reveal* → **MISSING**: `PasswordInput.Revealed:77` landed `5fcd39b` **2026-06-17 — already unblocked when the review was written**; `BuildPasswordInput` :1003-1109 has no revealed tile. *Caps-lock*, *strength* → **BLOCKED**: 0 hits in all of src |
| No OTP grouped / masked / invalid / busy | §C :1090 | **SPLIT** | *Invalid+busy* → **MISSING**: `InputOTP.HasError:87`, `IsBusy:109`; `BuildInputOtp` :1265-1326 = Lengths/Numeric/Disabled/In context. *Grouped+masked* → **BLOCKED**: no API |
| No TagsInput removal | §C :1090 | **PRESENT** | `TextInputDemos.cs:1127` "Live add / remove", `:1226-1239` (`RemoveTag`); `TagsInput.RemoveTag:99`. Commit `5ec5633`. Bonus "Invalid values" :1166 also landed |
| No Field optional-marker or error-icon | §C :1090 | **BLOCKED** + *ambiguous* | Field API = `Error:50` / `Required:64` only. `Required` **is** demoed (:1393-1401); error is text-only (:1402-1414). "Optional-marker" has no inverse API — as worded, not demoable |
| No size-ramp (CellSm/CellLg) section | §C :1090 | **BLOCKED** | No `InputSize` enum anywhere in src; `TextBoxBuilder` = Placeholder/MaxLength/Password/ReadOnly/Bind. TI-25's "catalog fiction" verdict stands |
| TextBox "Disabled" tile pixel-identical (TI-7) | §C :1091 | **STALE** — fixed | `VisualTreeRenderer.cs:63-64` applies the global 45% dim at Step 0. Commit `894fa7d` **2026-07-11 — one day after the review**. Tile :76-84 now renders visibly dimmed |

## Section D — Date/time + range (`Demos/RangeDemos.cs`, `Demos/DateTimeDemos.cs`)

| Gap (short) | Source | True status | Evidence |
|---|---|---|---|
| Vertical slider (DR-1) | §D :1468 | **PRESENT** | `Slider.Orientation` :61; `RangeDemos.cs:226` "Vertical orientation" (3 sliders, `Height = 160`). Commit `41e64e6` |
| Slider ticks (DR-6) | §D :1468 | **BLOCKED** | No `TickFrequency`/`ShowTicks` in src |
| Slider value tooltip (DR-7) | §D :1468 | **BLOCKED** | No `ShowValueTooltip` in src |
| Calendar range selection (DR-33) | §D :1468 | **PRESENT** | `Calendar.SelectionMode:193`, `RangeStart:207`, `RangeEnd:223`; `DateTimeDemos.cs:525` "Range selection" (preset + interactive). Commit `6fd370f` shipped src **and** demo together |
| DatePicker range / AllowClear (DR-31) | §D :1468 | **BLOCKED** (possibly deliberate) | No `AllowClear` in src; `DatePicker.cs:395` notes "not in decision 8's kept-API" — may be an intentional trim, not a pending gap |
| Segmented-field behaviors (DR-22) | §D :1468 | **PRESENT** — *ambiguous* | `Controls/SegmentedDateTimeField.cs` exists; DateInput rebuilt on it (`DateInput.cs:15`). `DateTimeDemos.cs:42-44` + sections :49-147. If the ask was "a section walking segment *keys*" (Left/Right, Up/Down clamp, auto-advance) → still missing; can't tell which was meant |
| No Culture demo section | §D :1469 | **MISSING** | Only DateInput has one (`DateTimeDemos.cs:69`). `BuildDatePicker` :262-429 and `BuildCalendar` :430-643 have none. `DatePicker.Culture:119` / `Calendar.Culture:174` both exist |
| Disabled RatingGroup not demoed | §D :1470 | **MISSING** | `RangeDemos.cs:544` "States" = Interactive :549 + Read-only :550-558 only. Every `Enabled` in the file is Slider/AngleSlider. Now more valuable: after `894fa7d` a disabled RatingGroup renders distinctly |

## Section E — Selection (`Demos/SelectionDemos.cs`)

| Gap (short) | Source | True status | Evidence |
|---|---|---|---|
| Described (two-line) checkbox/radio rows | §E :1747 | **BLOCKED** | No `Description`/`SubText` on `CheckBox.cs` or `RadioButton.cs` |
| Invalid/busy anywhere (S-18) | §E :1747 | **MISSING** (API since landed) | S-18 shipped: `HasError`+`IsBusy` on `CheckBox.cs:113,134`, `ComboBox.cs:56,76`, `MultiSelect.cs:48,68`, `ListBox.cs:176,195`. `SelectionDemos.cs` → **0 hits**. (RadioButton/SegmentedControl still lack both) |
| MultiSelect select-all + overflow-tooltip | §E :1747 | **MOSTLY PRESENT** | select-all → `SelectionDemos.cs:448` (`overflow.SelectAll()`, API `MultiSelect.cs:124`); overflow badge → :446-462 section. *Tooltip half* → **BLOCKED**: no `Tooltip` in `MultiSelect.cs`; badge is paint-only |
| Searchable combo (S-20) | §E :1747 | **BLOCKED** | No `Searchable`/`FilterText`/`ShowSearch` anywhere in src |
| ListBox multi-with-checkboxes + empty-state | §E :1747 | **BLOCKED** | `ShowCheckBoxes` exists only on TreeView (`TreeView.Checkbox.cs:17`). `ListBox.cs` has no `EmptyText` and no `Count == 0` render path — an "empty ListBox" demo would render blank, so the empty half is a src gap too (contrast `CascadeOverlay.cs:263`, which has one) |
| Disabled single segment | §E :1747 | **BLOCKED** | `SegmentedControl.Items` is `IList<string>` (:35); no `SegmentedItem` type exists — no per-segment `Enabled` |
| CascadeSelect page demos the anti-pattern (S-5) | §E :1747 | **STALE** — fixed | Commit `b913b7a` rebuilt it. `CascadeSelect.cs:15` doc: *"Full rebuild of the earlier N-ComboBox anti-pattern (Phase 7.7, finding S-5): that control's `Panel` base and `SetLevels` API are gone."* Demo rewritten :781-916 (3 sections incl. lazy branch + AllowBranchSelection) |
| Placeholders use banned ellipsis (S-30) | §E :1747 | **MISSING** — demo-wide | **48** ellipsis-bearing `Placeholder` assignments across 5 files: `TextInputDemos.cs` 24, `SelectionDemos.cs` 16, `KeyboardDemos.cs` 4, `ModalDemos.cs` 3, `MediaDemos.cs` 1. Src default also offends: `MultiSelect.cs:36` = `"Select…"`. Fix pattern already exists — the rebuilt CascadeSelect is ellipsis-free |

## Section F — Status + feedback

| Gap (short) | Source | True status | Evidence |
|---|---|---|---|
| Steps demoed only in ContainerDemos, belongs on Status | §F :2054 | **MISSING** — *organizational only* | Still `ContainerDemos.cs:34` Entry + `BuildSteps()` :718-880; `StatusDemos.cs` zero Steps. Control still named `Steps`. **But there is no "Status" category**: `ContainerDemos` (`ComponentDemos.cs:43`) and `StatusDemos` (:36) both default to `Category = "Components"` — only Layout (:52-54) and Keyboard (:56) get distinct groups. Moving the Entry changes **nothing user-visible** |
| Toast hover-pause | §F :2055 | **BLOCKED** | No `PauseOnHover` in src; `Toast.cs` has zero hover refs; countdown :294-297 unconditional |
| Toast stack cap | §F :2055 | **BLOCKED** | `PositionToasts` :213-229 iterates all of `_active` with no cap; no `MaxVisible`/`MaxToasts` |
| Steps done-check | §F :2055 | **STALE** — exists **and** demoed | `Steps.cs:73-77` `DrawCheck` ("Done: solid Primary disc; number replaced by a check"), glyph :155-159. Commit `42becdf`. Demoed via `CurrentStep`: `ContainerDemos.cs:745` (1 check), :760 (2), :775 (`CurrentStep = 4`, all 4) |
| Alert icons | §F :2055 | **STALE** — exists **and** demoed | `Alert.cs:87-91` draws `_variant.FixedGlyph()`; mapping `SemanticVariant.cs:82-91` (Default/Accent → `null` **by design**). Commit `2dbe50d`. Demoed `FeedbackDemos.cs:114,137,169` |
| FeedbackDemos "duration" 4s vs SF-13 | §F :2055 | **STALE** — no defect | Src default is still 4s (`Toast.cs:23`, :195); demo :466 shows `Default (4s)` — they match. SF-13 never landed; the note was forward-looking ("*will* change") |

## Section G — Overlays + navigation

| Gap (short) | Source | True status | Evidence |
|---|---|---|---|
| Menubar demoed under Overlays, not Navigation | §G :2565 | **STALE** — moot | **No "Overlays" category exists at HEAD**: `OverlayDemos` (`ComponentDemos.cs:38`) and `NavigationDemos` (:44) are both unwrapped → `Category = "Components"`. `rg '"Overlays"' samples/` → 0. Menu already sits beside TabControl/Sidebar. Entry is still in `OverlayDemos.cs:49-53` — source-file organization only. (Control is `Menu`; `navigation.md:119-122` calls it MenuBar) |
| No DropdownMenu-with-submenus demo | §G :2568 | **BLOCKED** | `MenuItemsView.cs:258`: *"DropdownMenu has no submenus — Right/Left are consumed no-ops"*; guards :230, :302 make a `HasChildren` row dead — that **is** ON-12. Adding this demo would showcase a bug. A **ContextMenu** submenu demo does exist (`OverlayDemos.cs:915-928`) |
| No `TabPosition.Left` + Underline demo | §G :2569 | **PRESENT** — *review was wrong* | `NavigationDemos.cs:179-191` — nested `foreach` Top/Left × Elevated/Underline/Segmented emits a "Left position - Underline variant" section. Commit `1346d3e` **2026-06-20 — three weeks before the review** |

## Section H — Modals + window shell

| Gap (short) | Source | True status | Evidence |
|---|---|---|---|
| StatusBar pattern demo | §H :2903 | **MISSING** | `rg StatusBar samples/Darkraise.Win32UIDemo/` → 0 (confirms the review). Buildable today from primitives — `Dialogs/FileBrowserView.cs:97,242` is a private composition. Spec: `window-shell.md:511`, `controls-catalog.md:123` ("a docked composition pattern") |
| Tool-window / borderless chrome demo | §H :2903 | **MISSING** — *may be an API gap first* | Demo never customizes chrome at all (`rg 'WindowChrome' samples/` → 0). Raw knobs exist (`WindowChrome.cs:22,41,50,102`), but the **named variants the spec promises don't**: no `ChromeVariant` enum, no `ToolWindow()` preset (`window-shell.md:49,122,124`) |
| `TintedCaption`-reserved example | §H :2903 | **MISSING** — rationale stale | MS-9 fixed by `4357823` (2026-07-11): `WindowDialog.cs:157-159` — *"Explicit opt-in only — setting `Variant` never enables this"* (default false). So the review's reason ("demos can't show a semantic dialog with a neutral caption at all") **no longer holds**. `rg TintedCaption samples/` → 0 (only tests set it) |
| Drawer-resize / Sheet-drag demo | §H :2903 | **BLOCKED** | `rg -i 'resiz\|drag' Controls/Drawer.cs` → 0. MS-31/32 still describe HEAD accurately |
| WindowTitleBar search / tab-strip slot variants | §H :2903 | **MISSING** (API exists) | `WindowTitleBar.Content:99` — doc: *"Typical use: menu strip, tab strip, breadcrumb"*. Spec `window-shell.md:214,216`. No demo sets it |
| Voice fixes per MS-36 | §H :2904 | **MISSING** — ask **is** concrete | All 4 cited sites unfixed: `ModalDemos.cs:844` `"OK"` confirm applied to every variant incl. Destructive "Delete this item?" (:838-841, reachable from :134); `WindowDialogDemos.cs:81` `DialogButtons.OKCancel` on "Delete item?", :91 dialog titled `"OK"`, :94 bare "Confirm". Fix sketch (:2887) names the change: verb-named confirms; destructive → AlertDialog |

## Section I — Containers + layout

| Gap (short) | Source | True status | Evidence |
|---|---|---|---|
| No dedicated DockPane page (CollapsedExtent + grip + bottom edge) | §I :3294 | **MISSING** — much narrower | No DockPane `Entry` (`ContainerDemos.cs` has 9; `PanelLayoutDemos.cs:25` is `DockPanel`, a different control). **But** commit `22b1a1c` added `DockPaneShowcases.cs`, wiring two live DockPanes into the shell (`ShellViewModel.cs:23-24`): Inspector :14-22 (`Right`, `ShowResizeGrip`, `CollapsedExtent = 36`) and Output :32-40 (`Bottom`, grip, `CollapsedExtent = 34`). All three features **are** demoed — as always-on chrome, not a browsable page |
| No Divider labeled/strong variants (CL-25) | §I :3294 | **BLOCKED** | `Divider.cs` (85 lines, read in full): only `Orientation:15` and `OnOverlay:38`. CL-25 not landed |
| No reduced-motion demo | §I :3294 | **MISSING** (API since landed) | `Theming/MotionSettings.cs` ships `AnimationsEnabled`/`Changed`/`Refresh()`/`Clamp()`, consumed by ~15-20 controls. `rg -i 'reduced.?motion\|MotionSettings\|AnimationsEnabled' samples/**/*.cs` → 0. **Caveat:** the override seam `AnimationsEnabledForTests` is `internal`, so a demo can only *observe* the OS setting, not toggle it |
| No keyboard walkthrough (containers) | §I :3294 | **PARTIAL** | `KeyboardDemos.cs` (`2e94c53`) covers intro/buttons/roving/sliders/menus/text-Tab-out/Esc. `rg 'Accordion\|Collapsible\|ScrollViewer\|Resizable\|TabControl\|Tree\|DataGrid' KeyboardDemos.cs` → **0**. The container/layout half is not closed |

## Section J — Data (`Demos/DataDemos.cs`)

| Gap (short) | Source | True status | Evidence |
|---|---|---|---|
| No busy/skeleton section (D-12) | §J :3550 | **MISSING** (API since landed) | `DataGrid.IsBusy:136` + `Chart.IsBusy:204` (commit `0a6f834`) with full skeleton painting (`DataGrid.cs:248 DrawSkeletonRows`, `Chart.cs:1204 PaintBusySkeleton`), reduced-motion-static, input suppression. `DataDemos.cs` → no `IsBusy`/`Skeleton`. (TreeView has no `IsBusy` → that third stays blocked) |
| No empty-source grid/tree/chart section (D-12) | §J :3550 | **BLOCKED** | `EmptyState\|EmptyText\|NoData` → 0 across `DataGrid.cs`, `Chart.cs`, `TreeView.cs`. D-12's empty half never landed |
| No row-density section | §J :3551 | **PRESENT** — *nuance* | `DataDemos.cs:1127` "Row metrics (compact 28px vs roomy 48px)" — `RowHeight = 28` (:1130) vs `48` (:1134); API `DataGrid.cs:102`. Commits `b6d364c`/`941ec4e`. The review's literal claim ("every grid uses the 36px default") is **false**. Nuance: raw px, not the `CellSm`/`CellLg` tokens data.md names — no Density enum exists in src |
| No striped-vs-separators toggle (D-17) | §J :3552 | **HALF PRESENT** | Striped demoed: `DataDemos.cs:1072` "Alternating rows (AlternativeMode)" (`DataGrid.cs:524` → `Surface1`). Separators still absent (`Separator\|RowSeparator` → 0), so the *toggle between the two* stays blocked |
| Chart keyboard / legend-hover (D-5/D-13) | §J :3553 | **SPLIT** | Both features **landed**: `Chart.cs` `Focusable:16`, `OnKeyDown:1010,1018`, legend arrow-cycling :1104-1108, Space toggle :1026-1027, hover-dim `_hoveredLegend:57` → :618, :670. *Legend-hover* → reachable inside `DataDemos.cs:2587` "Interactive — hover for tooltips, click legend entries to toggle", but never named. *Chart keyboard* → **MISSING**: `rg -i keyboard DataDemos.cs` → 0 |

## Section K — Code (CodeDisplay)

| Gap (short) | Source | True status | Evidence |
|---|---|---|---|
| Demo find bar contradicts spec anatomy (C-4) | §K :3790 | **STALE** — fixed | C-4 landed: `Controls/CodeDisplay.FindBar.cs` (282 lines) — `UseBuiltInFindBar:24` (default true), `ShowFindBar():38`, `ShowReplaceBar():49`. Demo rebuilt `CodeEditorDemos.cs:223-241`, its own comment says the built-in bar *"replaces the old hand-assembled external row here"*. Bonus: the `UseBuiltInFindBar = false` opt-out is demoed too (:406-424, :448). Commit `2d322fa` |
| No header strip / language chip | §K :3790 | **BLOCKED** | `HeaderStrip\|LanguageChip\|ShowHeader` → 0 across all `CodeDisplay*.cs`. Spec `code.md:58-62` |
| No disabled or invalid embedded editor | §K :3790 | **BLOCKED** | `rg Enabled CodeDisplay*.cs` → **0**: CodeDisplay never reads `Enabled` at all. No `IsInvalid`. Spec `code.md:124-125` |
| No empty state | §K :3790 | **BLOCKED** | `"Nothing to show yet"` (spec `code.md:139`) → 0 in src and samples |
| No busy skeleton | §K :3790 | **BLOCKED** | No `IsBusy`/`ShowSkeleton`/`IsLoading` on any CodeDisplay partial. Spec `code.md:126` |
| No Compact (12px) read-only variant | §K :3790 | **MISSING** (expressible today) | No named variant enum, but `CodeDisplay.FontSize:594` makes it expressible. Only `FontSize = 16f` at `CodeDisplayDemos.cs:116`; no 12f, no "Compact" section. Spec `code.md:106` |
| No focus-visible ring | §K :3790 | **MISSING** (state exists) | `CodeDisplay.cs:676` — `FocusRing = _showBorder && IsFocusVisible ? FocusRing.Default(Tokens) : null`, matching `code.md:122`. No demo. Caveat: interaction-time visual — needs a tabbable embedded editor + note, not a static cell |

## Section L — Media/motion (`Demos/MediaDemos.cs`)

| Gap (short) | Source | True status | Evidence |
|---|---|---|---|
| No ImageView page at all | §L :4048 | **MISSING** | `MediaDemos.cs:12-50` `Entries()` yields exactly 6, unchanged: QrCode :14, SignaturePad :19, CountdownTimer :29, Icon :34, Animate :35, Transition :40. `ImageView.cs:12` is public and ships with tests. `rg ImageView samples/` → **0** |
| Marquee has no demo ("fine, given removal") | §L :4048 | **STALE** — *premise wrong* | M-26 was **not** a deletion: `Marquee.cs:111` reads "Not-visible gating (M-26)". Marquee still ships (154 lines) **and is demoed** — `FeedbackDemos.cs:68-70` entry + `BuildMarquee()` :760. The review's own Section F says so; the Section L note is doubly stale |
| QrCode `QuietZone = 1` / `= 10` (band is 4–8) | §L :4049 | **MISSING** (violation live) | `MediaDemos.cs:209` `QuietZone = 1`, :225 `= 10`, and :228 advertises `= 10` as the section's copy-paste recipe. Spec `media-motion.md:197-198` ("never below 4; offer up to 8"). Src does not clamp (`QrCode.cs:94-100`) |
| Icon sizes 24 and 64 (sanctioned 16/20/32/48) | §L :4049 | **MISSING** (violation live) | `MediaDemos.cs:704-719` shows 16, 24, 32, 48, 64 in both snippet (:708-712) and live controls (:715-719). Spec `media-motion.md:38-48` = Inline 16 / Navigation 20 / Illustrative 32/48 → 24 and 64 unsanctioned, and **20 is absent** |
| Animate cells override preset durations | §L :4049 | **MISSING** (violation live) | Live, not just snippet: Spin 1.2s (:1069), Pulse 1.5s (:1082), Bounce 700ms (:1095), Ping 1.2s (:1108) → applied at :1180. Spec `media-motion.md:466-471` = 1000/2000/1000/1000 + *"Duration is fixed per preset; do not slow presets down for drama."* All four wrong |
| CountdownTimer page starts timers that pin 120fps repaints (M-2) | §L :4050 | **MISSING** — src fixed, demo not | `CountdownTimer.cs` now gates registration on `IsRunning` (:117), `Pause()`→`Unregister()` (:38), elapsed→Unregister (:98), dispose→Unregister (:134) — commit `f4f7b65`. But the demo now auto-starts **four** timers (:585, :602, :619, :636), and `countup` (:601, `CountingDown = false`) never elapses → `IsRunning` forever. **Unresolved:** whether `AppShell.cs:114-118` page caching keeps it ticking after navigating away was not traced to a conclusion |
| No Pause/Reset demonstration | §L :4050 | **PRESENT** | `MediaDemos.cs:635-683` "With controls" — Start :638, `pause.Click += controllable.Pause` :640, `reset.Click += controllable.Reset` :642. Commit `b6d364c` |
| No Elapsed demonstration | §L :4050 | **MISSING** (API exists) | `CountdownTimer.cs:24` `public event Action? Elapsed`; 0 matches in `MediaDemos.cs` |
| No Warning demonstration | §L :4050 | **BLOCKED** | No threshold API — surface is Remaining/Initial/CountingDown/IsRunning/Elapsed/Start/Pause/Reset (:19-44), while `media-motion.md:431` assumes colour thresholds |
| No reduced-motion demonstration (M-27) | §L :4051 | **MISSING** (API since landed) | Same as §I: `MotionSettings.cs` + `ThemeTokens.cs:138` + `NativeMethods.User32.cs:286` (SPI_GETCLIENTAREAANIMATION), consumed by ~20 controls. Zero demo hits. Same `internal` seam caveat |

---

## Count breakdown

**~50 review bullets → 62 independently-verifiable rows.**

| Bucket | Count |
|---|---|
| **PRESENT** — already demoed at HEAD | **16** |
| **STALE** — premise no longer applies | **8** |
| **MISSING — BLOCKED** on absent src APIs (not 8.6b work) | **21** |
| **MISSING — ACTIONABLE** now (demo-only work) | **17** |

Actionable total is 17 excluding the token-gallery page (already assigned to a concurrent agent).

**Of the 24 PRESENT+STALE rows, three were never true at all:** `TabPosition.Left` + Underline was demoed on 2026-06-20, three weeks *before* the review (§G); `PasswordInput.Revealed` had shipped 2026-06-17 (§C); and the Marquee "given removal" premise misread M-26, which was not-visible gating, not deletion (§L). The review also mis-stated §J's row-density ("every grid uses the 36px default" — `DataDemos.cs:1127` contradicts it).

## STILL MISSING, ranked by user-visible value

### Tier 1 — worth a Task 8.6b implementer

1. **Ellipsis placeholders (§E)** — 48 sites across 5 files, plus the `MultiSelect.cs:36` src default. Mechanical, touches the most-used controls, and the demo currently teaches banned copy. The rebuilt CascadeSelect already models the fix.
2. **MS-36 voice fixes (§H)** — the demo teaches `"OK"` as the confirm on a *destructive* dialog, on a page users copy from. 4 known sites, concrete fix sketch.
3. **QrCode QuietZone / Icon sizes / Animate durations (§L)** — three live spec violations advertised as copy-paste recipes. Icon is heavily used; :228 literally advertises the out-of-band value.
4. **Button Busy row (§B)** — `Button.IsBusy` shipped; Button is the most-used control; zero coverage on its own page.
5. **TextBox/InputOTP busy (§C)** — `TextBox.IsBusy` shipped **2026-07-15**, one day before this reconciliation, with no demo. Fresh instance of the §12(5) "when it lands, demo it" rule being missed.
6. **Selection invalid/busy (§E)** — S-18 shipped `HasError`+`IsBusy` on four selection controls; invalid is a core form state; zero coverage.
7. **ImageView page (§L)** — an entire shipped, tested control with no demo entry at all.
8. **InputGroup footer + banned `SubmitOnEnter` showcase (§C)** — same class as MS-36: the demo showcases a banned mapping. (Note: src never removed `SubmitOnEnter` either — arguably an src decision first.)

### Tier 2 — worthwhile, lower reach

9. DataGrid/Chart busy + skeleton (§J) — shipped `0a6f834`, undemoed; DataGrid is heavy.
10. Toggle icon-only (§B) — the spec's *primary* Toggle use case; `Toggle.Icon` exists.
11. Disabled RatingGroup (§D) — one tile; now renders distinctly after `894fa7d`.
12. Culture section for Calendar/DatePicker (§D) — APIs exist, only DateInput shows it.
13. StatusBar pattern demo (§H) — catalogued pattern, buildable today, zero hits.
14. PasswordInput revealed tile (§C); InputOTP invalid/busy (§C).
15. CodeDisplay Compact 12px + focus-visible ring (§K).
16. `TintedCaption` example (§H); WindowTitleBar search/tab-strip slot (§H) — both newly unblocked.
17. Reduced-motion demo (§I/§L) — but see the `internal` seam caveat: observe-only.
18. Chart keyboard nav (§J); CountdownTimer `Elapsed` (§L); CountdownTimer demo's 4 auto-started timers (§L).

### Tier 3 — cosmetic / near-zero reach

19. ButtonGroup sm/lg group; Toggle tooltips; Toggle "States" label nit; ToggleSwitch async-apply/revert; Swap CellSm size (§B).
20. DockPane dedicated page (§I) — the features are already live as shell chrome; only discoverability is missing.
21. Container/layout keyboard sections in KeyboardDemos (§I).
22. Focus-visible *labelled* sections (§B/§C) — ambiguous; the ring is already observable on the Keyboard Walk page.
23. **Steps Entry placement (§F)** — zero user-visible effect (no "Status" category exists). Recommend closing as won't-fix rather than doing it.
24. Tool-window / borderless chrome (§H) — likely needs the named `ChromeVariant` API first; not demo work.

## Ambiguities worth a decision rather than a guess

- **§D segmented-field (DR-22)** — "segmented-field behaviors" could mean "DateInput's segmented field is demoed" (**done**) or "a section walking the segment keys" (**not done**). Unresolvable from the wording.
- **§C Field "optional-marker"** — no inverse-of-`Required` API exists; as worded the gap is not demoable.
- **§I DockPane / §J legend-hover** — whether incidental exercise (live shell chrome; hover-dim reachable inside an "Interactive" section) counts as "demoed", or whether the bar is a *labelled* section naming the behavior. Reported against the stricter bar.
- **§G/§F category placement** — "category" in the review means the source-file class, not a sidebar group; only Layout and Keyboard have distinct sidebar categories. Both placement gaps are invisible to users.
- **§L M-2 residual** — whether the demo's never-elapsing `countup` timer keeps repainting after navigation depends on `AppShell` page-cache disposal, which was not traced to a conclusion. Flagged, not claimed.
