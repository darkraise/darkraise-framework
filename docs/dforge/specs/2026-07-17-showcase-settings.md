# Showcase App Spec — Settings ("Halcyon")

**Date:** 2026-07-17
**Track:** Win32UI showcase apps (`samples/Darkraise.Win32UIShowcase`)
**Mockup:** design mockup section `#showcase-settings`
**App folder/namespace:** `samples/Darkraise.Win32UIShowcase/Settings/` → `Darkraise.Win32UIShowcase.Settings.{ViewModels,Views,Controls}`

## 1. Purpose

A shippable desktop settings screen for a fictional app called **Halcyon**. The user sees a
custom-chrome window (app mark + title + caption buttons), a grouped sidebar with a search box and
a signed-in footer, and a scrolling content column of section cards — General, Appearance,
Notifications, Keyboard shortcuts, and a red-bordered Danger zone. Rows pair a label + description
with a live control (ToggleSwitch, ComboBox, Slider, accent swatches, a theme-mode picker with
mini window previews, Checkbox group, Kbd chords). A warning banner tracks unsaved changes with
Discard/Save actions, and a status bar shows version, identity, and last-saved time. This is the
MVVM showpiece: every control binds to a `SettingsViewModel`, dirty tracking is real, and the
Appearance card drives the actual `ThemeManager`.

## 2. Anatomy

Window: default **980 × 764**, min 800 × 600. `Window` with `Chrome` enabled (default
`TitleBarHeight` 36) and a `WindowTitleBar`.

```
Window
├─ WindowTitleBar (36px)
│  ├─ Icon slot: 16×16 app mark (rounded Panel, Primary fill, "H" 11px/700)
│  ├─ Title: "Halcyon — Settings" (app name 600, "— Settings" muted; painted title string)
│  └─ SystemCaptionButtons: Minimize / Maximize / Close (built in)
├─ DockPanel (fills client area)
│  ├─ Bottom: status bar — Panel Surface=Header, height 28, top border BorderSubtle,
│  │          HStack pad 0/12: Label 11 muted ×2 · Spacer(fill) · Icon Check 12 Success + Label
│  ├─ Left: Sidebar (framework Sidebar, ExpandedWidth 232, ShowCollapseToggle=false)
│  │  ├─ header slot: AdornedInput search (h 32, Leading=Icon Search 16, Trailing=Kbd "/")
│  │  ├─ SidebarSection "Preferences": General (selected) · Appearance · Shortcuts
│  │  ├─ SidebarSection "System": Notifications · Advanced
│  │  └─ Footer slot: HStack — Avatar(Sm,"QN") · VStack(name 12/600, "Personal workspace" 11
│  │     subtle) · Badge "Pro" Primary — top border BorderSubtle
│  └─ Fill: ScrollViewer (vertical, SurfaceBase, unified scrollbar)
│     └─ Center → VStack (MaxWidth 640, Padding 24/24/40, Gap 16 = SpacingLg)
│        ├─ Unsaved-changes Banner (Warning)
│        ├─ Page head: Label Heading "Settings" + Label 13 muted description
│        ├─ Card "General"        (4 rows)
│        ├─ Card "Appearance"     (3 rows, first stacked)
│        ├─ Card "Notifications"  (3 rows, second stacked)
│        ├─ Card "Keyboard shortcuts" (2 groups × 3 rows + header action)
│        └─ Card "Danger zone"    (BorderVariant=Destructive, 2 rows)
```

**Row primitive** (`SettingRow`, app-local helper returning a `Panel`): DockPanel — left VStack
(label 13/600 + description 12 muted, gap 2), right control cluster (HStack, gap 8), vertical
padding 12, 1px BorderSubtle divider between rows (skip after last). A `Stacked` overload puts the
info block above a full-width control block (used for the theme picker and the checkbox group).

**Card head:** HStack (gap 8): Icon 16 muted + Label card title (Emphasis 14/600) + optional
trailing Button docked right (Shortcuts card's "Restore defaults" Ghost/Sm with RotateCcw icon).

## 3. Control inventory

| Mockup element (class) | Win32UI control | Variant / props |
|---|---|---|
| `.titlebar` + `.caption-buttons` | `WindowTitleBar` + built-in `SystemCaptionButton`s | Title "Halcyon — Settings"; ShowMinimize/Maximize/Close all true |
| `.app-mark` | small `Panel` in `WindowTitleBar.Icon` slot | 16×16, CornerRadius 4, Primary fill, centered Label "H" (solid fill; mockup gradient dropped — see §8) |
| `.sidebar` | `Sidebar` | ExpandedWidth 232, no collapse toggle |
| `.sb-search` | `AdornedInput` | Leading `Icon` Search 16, Trailing `Kbd` "/", Placeholder "Search settings", SurfaceSunken background |
| `.sidebar-label` | `SidebarSection` | Title "Preferences" / "System" |
| `.sidebar-item` (+ `is-selected`) | `SidebarItem` | icon 20px per mockup (SlidersHorizontal, Palette, Keyboard, Bell, Wrench); `IsActive` on current |
| `.item-badge` (Notifications "3") | — | **GAP §8.3** — SidebarItem has no trailing slot; omit or add `TrailingBadge` |
| `.sb-foot` | `Sidebar.Footer` slot | HStack: `Avatar` (Sm, Initials "QN") + labels + `Badge` Text="Pro" Primary |
| `.unsaved-banner` | `Banner` | Variant=Warning, Icon=Info, Text "You have unsaved changes — N settings changed on this page"; `Action` = HStack of Button Ghost/Sm "Discard" + Button Primary/Sm "Save changes" |
| `.card` | `Card` (via `View.Card`) | default; SurfaceRaised + border, Raise-1 |
| `.card.danger` | `Card` | `BorderVariant = SemanticVariant.Destructive`; title Label `TextColor = ThemeColor.Destructive`, Icon TriangleAlert destructive |
| `.switch` | `ToggleSwitch` | `.Bind(vm, x => x.LaunchAtStartup)` etc. |
| `.input.combo` (Language, Quiet hours) | `ComboBox` | Width 236; string items; leading globe/moon glyph inside trigger is **GAP §8.2** (omit) |
| `.path-input` | read-only `TextBox` (Width 196, mono 12) or `AdornedInput` with Leading Icon Folder | + `Button` Secondary "Choose folder…" (opens framework folder dialog) |
| `.help` + `.tooltip` | `Icon` (CircleHelp 14, muted) + `View.Tooltip(target, text, PopoverPlacement.Right)` | 208px wrap width |
| `.theme-seg` (mini window previews) | **GAP §8.1** — app-local `ThemeModeTile` ×3 in UniformGrid | selectable cards, §2 current-item marker + §6 states, check glyph on selected |
| `.swatches` / `.swatch-custom` | **GAP §8.4** — app-local `AccentSwatchRow` | 22px circles; selected = 2px surface + 2px Primary ring (BoxShadow-style ring); custom = dashed border + Plus icon, opens `Popover` hosting `ColorPicker` |
| `.slider` + `.slider-value` | `Slider` | Width 168, Min 100 Max 200 Step 5, `.Bind(vm, x => x.InterfaceScale)`; trailing Label mono 12 muted "125%" |
| `.check-group` | 4 × `CheckBox` in WrapPanel | gap 12/16; `.Bind` each to vm |
| `.chord` (`.kbd`) | `Kbd` per key + Label "+" (11 subtle) in HStack gap 4 | shortcut names Label 13 |
| `.sc-group-label` | Label 11/600 subtle | "Global" / "Editor" |
| `.btn secondary/primary/ghost/destructive` | `Button` | ButtonVariant.{Secondary,Primary,Ghost,Destructive}; Sm where mockup uses `.sm`; icons via `Button.Icon` (Trash2 on "Clear cache", RotateCcw on "Restore defaults") |
| `.statusbar` | Panel Surface=Header h 28 | Labels 11 muted; Check icon Success; "2 min ago" mono |
| scroll column | `ScrollViewer` + Center + VStack `MaxWidth = 640` | thin unified scrollbar (framework default) |
| save confirmation | `Toast.Show` (Success, "Settings saved") | on Save |
| destructive confirms | `AlertDialog` | "Clear cache" (Warning verb) and "Reset all settings" (Destructive verb, names consequence) |

## 4. Data model + seed data

`SettingsModel` (plain mutable class, all values constant-seeded — no RNG needed):

```csharp
bool   LaunchAtStartup      // saved: false   current: true   ← dirty
bool   ReopenLastWorkspace  // false
string Language             // "English (United States)"
       // items: English (United States), German, French, Russian, Vietnamese,
       // Chinese (Simplified), Japanese, Korean  (mirrors Darkraise.Translation.Languages)
string DefaultProjectFolder // @"D:\Projects\Halcyon"
ThemeMode ThemeMode         // initialized from ThemeManager.Mode at open
AccentChoice Accent         // Teal (selected); presets: Teal, Blue, Violet, Indigo, Cyan, +Custom
double InterfaceScale       // saved: 100     current: 125    ← dirty
bool   DesktopNotifications // true
bool   NotifyMentions       // saved: false   current: true   ← dirty
bool   NotifyJobFailures    // saved: false   current: true   ← dirty
bool   NotifyComments       // false
bool   NotifyWeeklyDigest   // false
string QuietHours           // "10:00 PM – 7:00 AM"; items: Off, 9:00 PM – 6:00 AM,
                            // 10:00 PM – 7:00 AM, 11:00 PM – 8:00 AM
```

The VM holds a **saved snapshot** and the **current values**; the four deltas above are seeded so
the app opens matching the mockup exactly ("4 settings changed", banner visible) and Discard/Save
are both demonstrable from first launch. Shortcuts are a fixed readonly list of
`(group, name, string[] keys)` — Global: Ctrl+K, Ctrl+Shift+P, Ctrl+B; Editor: F2, Alt+Shift+F,
F11. Status bar strings are constants: "Halcyon 2.4.1 (64-bit)", "Signed in as
quang@halcyon.app", "Last saved 2 min ago". Cache size "1.2 GB" is a constant in the row text.

## 5. Interactions — works vs. dressing

**Must actually work**
- Caption buttons: minimize/maximize/close (framework behavior).
- Sidebar navigation: clicking an item sets `IsActive` and smooth-scrolls the ScrollViewer to the
  matching card (General→General, Appearance→Appearance, Shortcuts→Shortcuts,
  Notifications→Notifications, Advanced→Danger zone).
- All toggles, checkboxes, combos, the slider, theme tiles, and accent swatches: two-way against
  the VM; every change recomputes `DirtyCount`/`IsDirty`.
- Unsaved banner: visible only while dirty; text shows live count; **Discard** restores the
  snapshot into every control (and re-applies snapshot theme/accent); **Save** commits snapshot =
  current, shows Success `Toast`, sets status bar to "Last saved just now", hides banner.
- Theme mode tiles: clicking calls `ThemeManager.SetMode(Light|Dark|System)` immediately —
  the whole process re-themes live (this is the app's hero moment).
- Accent swatches: `ThemeManager.SetAccent(AccentPreset.X)`; the custom swatch opens a `Popover`
  hosting `ColorPicker` + "Apply" → `ThemeManager.SetAccent(customColor)`.
- Quiet-hours help icon: real hover `Tooltip`, placement Right.
- "Choose folder…": opens the framework folder-picker dialog; result writes the path row.
- "Clear cache": `AlertDialog` confirm → Success toast "Cache cleared".
- "Reset all settings": destructive `AlertDialog` ("Reset all settings" verb) → VM resets to
  defaults, theme/accent re-applied, dirty state recomputed.
- "Restore defaults" (Shortcuts): shows an informational toast (list itself is fixed).
- `/` key while the window is focused moves focus into the sidebar search box.

**Static dressing (explicitly out of scope)**
- Search box does not filter (typing works, no results behavior).
- Shortcut chords are not editable/recordable.
- Interface-scale slider changes the model + "%" label only — the framework has no UI-scale
  capability (§8.5); nothing visually rescales.
- Sidebar footer (avatar/name/Pro badge), Notifications badge count, status-bar identity/version
  strings: fixed.
- Language/quiet-hours selections change the model only (no localization, no scheduling).
- Maximize layout is plain reflow (column stays centered at 640).

## 6. MVVM shape

- `SettingsViewModel : DarkraiseScreen`, marked `[ViewModel]` (scanned via the sanctioned
  assembly-scanning seam; AOT-safe). Exposes the properties in §4 plus `IsDirty`, `DirtyCount`,
  `LastSavedText`, and `RelayCommand`s: `Save`, `Discard`, `ClearCache`, `ResetAll`,
  `ChooseFolder`, `RestoreShortcutDefaults`.
- `SettingsView : ViewBase<SettingsViewModel>` (namespace convention
  `...Settings.ViewModels` → `...Settings.Views` for `ViewLocator`). `BuildView` composes §2 with
  the `View.*` fluent API; bindings via `BindingExtensions`/builder `.Bind(...)`
  (`ToggleSwitchBuilder.Bind`, `CheckBox.Bind`, `Slider.Bind`, `Label.BindText` for banner count
  and last-saved; `BindVisibility` for the banner). ComboBox uses `SelectionChanged` → VM setter
  (no combo Bind helper exists; event wiring is idiomatic).
- Launcher integration: the showcase home window's Settings card resolves the VM from the
  container and opens a new `Window` (multi-window; `ShutdownMode.OnLastWindowClose` keeps the
  process alive). `OnCleanup` unsubscribes any `ThemeManager.TokensChanged` handlers in the
  app-local controls.

## 7. Theming

- Everything uses default tokens; both themes must come free. Two custom-painted spots:
  - **ThemeModeTile previews** paint a fixed miniature palette per tile (light tile = light-theme
    constants, dark tile = dark constants, system = split), mirroring the mockup's decorative
    scrim; they intentionally do NOT track live tokens except the Primary chip/rail dot, which
    uses `Tokens.Primary` so the preview follows the chosen accent. Rail = SurfaceSunken tone,
    lines = ForegroundSubtle at reduced alpha.
  - **AccentSwatchRow** circles use fixed accent hues (Teal/Blue/Violet/Indigo/Cyan from
    `AccentPalette`); selection ring = 2px gap ring in `Tokens.Primary` — resync on
    `TokensChanged`.
- Because theme/accent changes are process-global, the launcher and any other open showcase
  windows re-theme too — accepted and demonstrated, not a bug. Showcase app config sets
  `PersistTheme = false` so captures always boot in a known state.

## 8. GAPS (checked against the control set)

1. **SegmentedControl custom segment content.** Evidence: `SegmentedControl.AddItem(string text,
   IconKind? icon = null)` is the only item API (Controls/SegmentedControl.cs:71) — no per-segment
   control tree, so the mini window-preview tiles can't be hosted. **Proposal:** app-local
   `ThemeModeTile` (Panel-based selectable card ×3 in a UniformGrid) implementing the §6 state
   contract and §2 marker manually. No framework change.
2. **ComboBox leading icon in the trigger.** Evidence: `ComboBox.Items` is `List<string>`; the
   trigger paints text + chevron only (Controls/ComboBox.cs). **Proposal:** omit the globe/moon
   glyphs (acceptable deviation). Optional framework enhancement if the track wants parity: an
   `IconKind? LeadingIcon` painted before the text — small, but defer unless another showcase app
   needs it.
3. **SidebarItem trailing badge** (Notifications "3"). Evidence: `rg "Badge|Trailing"
   Controls/SidebarItem.cs Controls/Sidebar.cs` → no hits; item API is icon + label + IsActive.
   **Proposal:** omit the badge, or (preferred, tiny) add `string? TrailingText` rendered
   right-aligned as a Primary badge pill — flag to controller since Sidebar is shared.
4. **Accent swatch row.** No swatch-circle control exists (checked control list; `ThemeSettings`
   has an internal Accent axis editor but is a full settings panel, wrong shape for one row).
   **Proposal:** app-local `AccentSwatchRow` of custom-painted circular buttons calling
   `ThemeManager.SetAccent(...)`; custom swatch = `Popover` + existing `ColorPicker`. No
   framework change.
5. **Interface scale.** No UI-scale capability: `ThemeAxis` = Mode/Preset/Background/Accent/
   Radius/WindowBorderIntensity/AccentTitleBar/Density; `ThemeManager` has no scale API.
   **Proposal:** keep the slider model-only (declared dressing in §5); do not invent DPI scaling.
6. **Status bar / gradient app mark — checked, no gap.** Status bar composes from
   `Panel Surface=Header`; the 16px app mark uses a solid Primary fill instead of the mockup's
   two-stop gradient (not worth custom paint; revisit only if the launcher wants branded marks).

## 9. Acceptance checklist

- [ ] `dotnet build "Darkraise Framework.slnx"` succeeds; showcase project stays AOT-publishable
      (`dotnet publish -c Release -r win-x64` on the showcase csproj, no trim/AOT warnings beyond
      the demo's baseline).
- [ ] `csharpier check .` clean; DRUI020 token analyzer reports no errors.
- [ ] Launch: showcase home → Settings card opens the Halcyon window (own window; closing it
      returns to the launcher without exiting).
- [ ] Window chrome: min/max/close work; title reads "Halcyon — Settings".
- [ ] Boots dirty: Warning banner visible, "4 settings changed"; Discard reverts all four and
      hides the banner; re-dirty then Save → Success toast + "Last saved just now" + banner hides.
- [ ] Theme tiles switch Light/Dark/System live across all open showcase windows; accent swatches
      restyle Primary everywhere; custom swatch opens ColorPicker popover and applies.
- [ ] Sidebar items scroll to their cards and show the current-item marker; `/` focuses search.
- [ ] Quiet-hours tooltip opens to the right on hover; combos open, select, and update the model.
- [ ] Danger zone: both confirms show AlertDialogs with consequence-naming verbs; Reset restores
      defaults including theme/accent.
- [ ] Both-theme captures of the full window (existing capture harness), plus one capture with the
      ColorPicker popover open.
- [ ] Suite still green: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj` (bounded
      timeout; `dotnet build-server shutdown` after).
