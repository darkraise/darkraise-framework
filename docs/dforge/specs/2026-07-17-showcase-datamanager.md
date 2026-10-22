# Showcase app spec — Data manager ("Northwind admin")

Source mockup: `#showcase-datamanager` fragment (design-system artifact, "In practice" section).
Target: `samples/Darkraise.Win32UIShowcase`, folder `DataManager/`, namespace
`Darkraise.Win32UIShowcase.DataManager`. Launched from the showcase home window; opens in its OWN
top-level `Window` (multi-window is supported: `Window.Show()`, static
`Window.ShutdownMode = OnLastWindowClose`, `Window.OpenWindowCount`).

## 1. Purpose

A full CRUD admin screen that wires the system together end-to-end: custom window chrome with an
app-menu titlebar, sidebar navigation with the current-item marker, an app bar with a view
switcher, a live filter row (search + status + date range), a DataGrid with checkbox selection,
sorting, custom-painted cells and per-cell inline editing, a bulk-action selection bar, real
pagination, a status bar, and modal edit/delete dialogs. The user sees "Northwind admin" — a user
directory of 42 people they can search, filter, sort, page, bulk-select, edit in a dialog, and
delete behind a destructive confirmation.

## 2. Anatomy

Window: `Window`, initial 1120×720, minimum ~900×620 (mockup `min-height: 620px`), resizable.

- **Titlebar** — `Window.TitleBar` (`WindowTitleBar`):
  - `Icon` = 18×18 custom-painted tile: `RadiusSm`-rounded rect, linear gradient
    `Primary → Primary.Pressed`, centered "N" 11px/600 (`dm-appicon`). D2D-free per §11.
  - `Title` = "Northwind admin" (titlebar renders it muted/600 already).
  - `Content` = `Menu` (menu bar) with items File · Edit · View · Help (see §5).
  - System buttons: defaults (min/max/close).
- **Root body** — `DockLayout`:
  - Bottom: **status bar** — `Panel`, height 28, `SurfaceHeader` background, 1px top border
    `BorderSubtle`, horizontal stack, `SpacingMd` gaps, 11px `ForegroundMuted` labels
    (`dm-statusbar`).
  - Fill: **body row** — `DockLayout`: left `Sidebar` (`ExpandedWidth = 208`), fill = main column.
- **Sidebar** — `Sidebar` with three `SidebarSection`s and a `Footer`:
  - "Workspace": Dashboard (LayoutDashboard), Activity (Activity)
  - "Directory": **Users (selected)** (Users), Teams (Layers), Roles & permissions (Shield)
  - "System": Audit log (FileText), Settings (Settings)
  - `Footer` = user row: `Avatar` Sm "NO" + two-line stack (600/12 "Nadia Osei",
    11 `ForegroundSubtle` "Workspace admin"), 1px top border `BorderSubtle` (`dm-sidebar-user`).
  - Current item = `SidebarItem.IsActive` (framework paints the §2 marker: 1px Primary border +
    14% fill). `ShowCollapseToggle = false` (mockup has none).
- **Main column** — vertical `StackLayout`, padding `SpacingLg SpacingLg SpacingMd`, gap
  `SpacingMd` (`dm-main`):
  1. **App bar** — horizontal stack: left = title block (20px/600 "Users" + `Badge` "42" default
     variant in a row; below, `t-small` muted "Manage who can sign in to Northwind and what they
     can change."); right (spacer-pushed) = `SegmentedControl` Filled, items
     `AddItem("Table", IconKind.Table)` / `AddItem("Cards", IconKind.LayoutGrid)`, 14px icons.
  2. **Filter row** — horizontal stack, gap `SpacingSm`:
     search `AdornedInput` (flex, ~220–340 wide), status `ComboBox`, date-range trigger (§8 gap
     composite), spacer, `Button` Secondary "Export" (Download icon), `Button` Primary "Add user"
     (Plus icon).
  3. **Selection bar** (visible only while rows are checked) — `Panel`: `SelectionFill`
     (Primary 14%) background, 1px `Border`, `RadiusMd`, padding `Xs/Sm/Xs/Md`
     (`dm-selectionbar`). Children: 600/12 count label, ghost Sm buttons "Assign role" (Shield),
     "Deactivate" (UserMinus), 1×18 divider panel, ghost Sm destructive-colored "Delete" (Trash),
     spacer, icon-only ghost Sm close (X) that clears the check set.
  4. **Grid card** (fills remaining height) — vertical dock: fill = `DataGrid`; bottom =
     **pagination footer** `Panel` (`dm-gridfoot`): `SurfaceHeader` background, 1px top `Border`,
     padding `Sm/Md`: `t-small` muted "Showing 1–8 of 42 users", spacer, "Rows per page" label +
     `ComboBox` (8/16/32) + `Pagination` control.

## 3. Control inventory

| Mockup element (CSS class) | Win32UI control | Variant / notable props |
|---|---|---|
| `.titlebar` + `.dm-menu-items` | `WindowTitleBar` + `Menu` in `Content` | `MenuItem` trees, `ShortcutText` |
| `.dm-appicon` | custom-painted 18px `Panel` (or `Control`) | gradient tile + "N" |
| `.sidebar`, `.sidebar-item.is-selected` | `Sidebar`/`SidebarSection`/`SidebarItem` | `IsActive` marker per design-system §2 |
| `.avatar.sm` (sidebar, cells) | `Avatar` | `Size = Sm`, `Initials`, `IdentityKey` = email, `UseIdentityColor = true` |
| `.badge` ("42", roles) | `Badge` | count: `BadgeVariant` Default; roles: Default (Admin) / Secondary (Editor/Viewer) |
| `.segmented .seg` | `SegmentedControl` | `Filled`, `AddItem(text, icon)`, `SelectionChanged` |
| `.input.dm-search` + `.kbd` | `AdornedInput` | `Prefix` = `Icon` Search 16; `Suffix` = HStack of two `Kbd` (`Ctrl`, `K`, `KbdSize` Sm); `Placeholder = "Search name or email"` |
| `.input.dm-combo` (status) | `ComboBox` | Items: All statuses / Active / Invited / Suspended / Deactivated |
| `.input.dm-combo` (date range) | composite — see GAP-1 | trigger + `Popover` + `Calendar` (`SelectionMode = Range`) |
| `.btn.secondary` / `.btn.primary` | `Button` | `ButtonVariant.Secondary` / `.Primary`, leading `Icon` 16 |
| `.dm-selectionbar` | `Panel` composition | see §2.3; ghost buttons = `ButtonVariant.Ghost`, Sm |
| `.dgrid` table | `DataGrid` | `ShowSelectionColumn`, `ShowSelectAllHeader`, `IsSortable`, columns below |
| `.checkbox.is-mixed` header | built-in select-all header | tri-state comes with `ShowSelectAllHeader` |
| `.dm-name` cell | `DataGridColumn.Custom<User>` | paints `Avatar`-style disc + 600-weight name (custom paint keeps virtualization) |
| `td.dm-email` | `DataGridColumn.Custom<User>` | Cascadia Mono 12px `ForegroundMuted`; `EditorKind.Text` via `GetEditValue`/`SetValue` |
| Role badge cell | `DataGridColumn` with `EditorKind.Combo` | display via `CustomPaint` badge chip; `ComboOptions` = Admin/Editor/Viewer |
| `.dm-status` dot cell | `DataGridColumn.Custom<User>` | 8px dot: Success/Info/Warning/`ForegroundSubtle` + 12px muted text |
| `td.dm-when` | `DataGridColumn.Custom<User>` | relative-time string, 12px muted, not editable |
| `.dm-actions-cell` kebab | `DataGridColumn.Custom<User>` + `CustomClick` | opens `DropdownMenu` (Edit / Assign role / Deactivate / — / Delete `SemanticVariant.Destructive`) |
| `.dm-pager` | `Pagination` | `Variant = Default`, `CurrentPage`/`TotalPages`, `PageChanged` |
| `.dm-perpage` | `ComboBox` | default 32px height — see GAP-3 (mockup shows 24) |
| `.dm-statusbar` | `Panel` composition | labels + 12px `Icon` RefreshCw |
| `.dialog.dm-dialog-edit` | `ModalDialog` | `CardWidth = 400`, `Title = "Edit user"`, `Dismissible`, backdrop blur default |
| `.field` rows in dialog | `Field` | `Label`, `Input`, `Hint` ("Editors can create and edit records but can't manage users.") |
| `.dm-switchrow` | `Panel` (1px `Border`, `RadiusMd`, `SpacingMd` padding) | text stack + `ToggleSwitch` |
| `.dialog.dm-dialog-alert` | `AlertDialog` | `Variant = Destructive`, `BadgeIcon` = TriangleAlert, `ConfirmText = "Delete 2 users"`, `Confirmed` event |

Note: the mockup paints BOTH dialogs over one scrim to show both states at once — in the app they
are separate flows (edit vs. delete confirmation), never simultaneous.

## 4. Data model + seed data

```csharp
enum UserRole { Admin, Editor, Viewer }
enum UserStatus { Active, Invited, Suspended, Deactivated }

sealed class User            // mutable — grid edits and dialog saves write back
{
    public required string Name { get; set; }
    public required string Email { get; set; }
    public UserRole Role { get; set; }
    public UserStatus Status { get; set; }
    public DateTime? LastActiveUtc { get; set; }   // null => Invited, renders "—"
}
```

- **42 users total.** Fixed clock anchor `2026-07-06T14:00` (matches the mockup's
  "Apr 6 – Jul 6, 2026" filter) so relative labels ("2 minutes ago", "Yesterday", "May 28")
  reproduce byte-for-byte in captures. All seed data from a `Random(42)` + fixed name/domain
  tables — no wall clock, no network.
- The 8 mockup users are seeded verbatim: Amara Diallo (Admin/Active/2 min), Jonas Weber
  (Editor/Active/1 h), Mai Tran (Editor/Active/3 d), Priya Natarajan (Viewer/Invited/—),
  Tomás Herrera (Editor/Active/yesterday), Grace Kim (Admin/Active/4 d), Louis Moreau
  (Viewer/Suspended/May 28), Sofia Ricci (Editor/Deactivated/Jun 30). Emails
  `first.last@northwind.dev`.
- Remaining 34 generated: roles ≈ 4 Admin / 14 Editor / 16 Viewer; statuses ≈ 26 Active /
  3 Invited / 3 Suspended / 2 Deactivated; `LastActiveUtc` spread over the 90 days before the
  anchor. Initial sort Name ascending — page 1 is the first 8 alphabetically (row order will not
  match the mockup's illustrative order; parity target is "recognizable", not row-identical).
- Status dot mapping: Active→`Success`, Invited→`Info`, Suspended→`Warning`,
  Deactivated→`ForegroundSubtle`.

## 5. Interactions — works vs. dressing

**Must work:**
- **Sidebar navigation**: clicking any item moves `IsActive` and swaps the main column. Users is
  the real screen; the other six show a shared empty-state placeholder ("Nothing here yet — this
  showcase implements Users." + hint), so navigation is real but cheap.
- **Search**: live substring filter over Name + Email (case-insensitive). **Ctrl+K** focuses the
  search box via `Window.PreviewKeyDown`.
- **Status filter**: ComboBox narrows to one status; "All statuses" clears.
- **Date-range filter**: range from the Calendar popover filters `LastActiveUtc` (null/Invited
  rows pass only when no range set). Default range Apr 6 – Jul 6, 2026.
- **Sorting**: header click cycles asc/desc on Name, Email, Role, Status, Last active
  (`SortChanged` → re-sort the filtered list, deterministic comparers).
- **Checkbox selection**: built-in selection column; header tri-state select-all;
  `CheckedChanged` drives selection-bar visibility, its "N users selected" count, and the status
  bar.
- **Bulk actions**: Assign role → `DropdownMenu` (Admin/Editor/Viewer) applied to checked rows;
  Deactivate → sets status; Delete → destructive `AlertDialog` naming the first two + count,
  `Confirmed` removes them and clears checks; X clears checks.
- **Per-cell inline editing**: Email (`EditorKind.Text`) and Role (`EditorKind.Combo`)
  double-click-to-edit, Enter commits / Esc cancels (`CellEdited` writes the model). This is the
  framework's editing idiom standing in for the mockup's whole-row edit — see GAP-2.
- **Row kebab menu**: Edit (opens edit dialog), Deactivate, Delete (single-user AlertDialog).
- **Edit dialog** (`ModalDialog`): fields prefilled; Save writes back and refreshes grid; Cancel
  / scrim / Esc dismiss. **Add user** opens the same dialog blank and appends on Save.
- **Pagination**: real paging of the filtered+sorted list; rows-per-page combo (8/16/32) re-pages
  and resets to page 1; "Showing X–Y of N users" and the Badge "42"/status-bar counts stay live.
- **View switcher**: Table ↔ Cards swaps the grid for a `WrapPanel` of `Card`s (avatar, name,
  mono email, role badge, status dot) over the same filtered data. Minimal but functional;
  selection state does not carry over.
- **Menu bar**: File → Close window; View → Light / Dark / Follow system (global `ThemeManager`);
  Help → About (info `AlertDialog`). Edit → disabled placeholder items (`IsEnabled = false`).

**Static dressing:** "Synced 2 minutes ago" status-bar text (fixed string + icon); Export button
shows a `Toast` ("Exported 42 users to CSV") without writing files; sidebar footer user row;
placeholder pages behind the six non-Users sidebar items.

## 6. MVVM shape

MVVM (data-driven app, per track architecture): `DarkraiseScreen` + `ViewBase<TViewModel>` +
ViewLocator convention.

- `DataManagerViewModel : DarkraiseScreen` — owns the seeded `List<User>`, filter state
  (`SearchText`, `StatusFilter`, `RangeStart/End`), sort state, `PageIndex`/`PageSize`, checked
  set, and derived `PagedUsers` + count strings. Exposes methods/commands: `ApplyFilters()`,
  `SetSort`, `BulkAssignRole`, `BulkDeactivate`, `DeleteUsers`, `SaveUser`, `AddUser`. No UI
  types leak into the VM beyond what `DarkraiseScreen` provides.
- `DataManagerView : ViewBase<DataManagerViewModel>` — `BuildView` composes §2 with the fluent
  `View.*` builders; pushes `PagedUsers` into `DataGrid.ItemsSource` and re-pushes on VM change
  (grid rebind on filter/sort/page); wires control events → VM methods. Dialogs (`ModalDialog`,
  `AlertDialog`) are view-owned, calling VM methods on confirm.
- Window creation: the launcher resolves the VM from the container, wraps it in its view, and
  hosts it in a new `Window` (title "Northwind admin"); `[ViewModel]` attribute for scanning.
  The shared `AppShellView` is NOT used — this app needs its own titlebar menu, status bar, and
  sidebar footer, so it composes `Window` + `Sidebar` directly.

## 7. Theming

Nothing beyond default tokens. Both themes must render correctly with zero app-side branching:
status dots and badges use semantic token sets; the selection bar uses the named `SelectionFill`
primitive; avatars use built-in identity coloring (`IdentityKey` = email). The only custom paint
is the 18px titlebar app tile (Primary→Primary.Pressed linear gradient — "free" per design-system
§11) and the grid's custom cell painters, all token-sourced.

## 8. GAPS

1. **Date-range picker trigger — real gap.** `Calendar` supports `CalendarSelectionMode.Range`
   (`RangeStart/RangeEnd/RangeChanged`), but both trigger controls are single-date:
   `DatePicker.SelectedDate` (one `DateTime?`) and `DateInput.Value` (one `DateOnly?`) — verified
   in `src/Darkraise.Win32UI/Controls/DatePicker.cs` and `DateInput.cs`; no `DateRangePicker`
   exists in `Controls/`. **Minimal approach:** app-level composite — a bordered trigger
   (calendar icon 16 + "Apr 6 – Jul 6, 2026" + chevron, TextBox-like box) opening a `Popover`
   hosting `Calendar` in Range mode; commit on second press. Candidate for later promotion to a
   framework `DateRangePicker`, not built in this track.
2. **Whole-row transactional editing — adapted, no framework change proposed.** The mockup's
   `tr.dm-editing` shows a row-wide edit mode with per-row Save/Cancel buttons. `DataGrid`
   provides per-CELL editing only (`DataGridColumn.Editor`/`EditorKind`, `CellEditCommitting`,
   `CellEdited` — `DataGrid.Editing.cs`). Spec maps the intent onto per-cell editing (Email,
   Role); full-profile edits go through the edit dialog, which the mockup also shows.
3. **Compact (24px) ComboBox — minor.** The rows-per-page combo is `CellSm` (24px) in the mockup;
   `ComboBox` exposes no size ramp (public surface: `Items`, `SelectedIndex`, `Placeholder`,
   `HasError`, `IsBusy` — no `SizeVariant`, unlike `Pagination.SizeVariant`). Use the default
   32px combo; a `FontSize` ramp on ComboBox is a possible later polish item.
4. **Selection bar / status bar — not gaps.** No dedicated controls exist (only
   `Dialogs/FileBrowserView.cs` mentions a status bar), but both are honest `Panel` compositions
   from existing primitives; no framework change needed.
5. **Menu hosted in the titlebar — integration risk, not a gap.** `Menu` is a real menu bar
   (opens `MenuPopup`s) and `WindowTitleBar.Content` accepts any control, but `Menu`'s box style
   paints a `SurfaceHeader` fill + 1px bottom separator meant for standalone placement
   (`Menu.ComputeBoxStyle`). Verify visually inside the titlebar; if the separator clashes, the
   minimal fix is a `ShowBottomSeparator` bool on `Menu` (one property, default true).

## 9. Acceptance checklist

- [ ] `dotnet build "Darkraise Framework.slnx"` green, incl. new `Darkraise.Win32UIShowcase`
      project; `csharpier check` clean; DRUI020 token analyzer raises nothing.
- [ ] AOT publish smoke of the showcase project succeeds (same settings as Win32UIDemo).
- [ ] Launcher home window lists Data manager; launching opens a separate resizable window with
      custom chrome (min/max/close work, titlebar menu opens popups, File → Close closes only
      that window).
- [ ] Sidebar: Users marked with 1px Primary border + 14% fill; clicking other items moves the
      marker and shows the placeholder page; footer user row renders.
- [ ] Search (incl. Ctrl+K focus), status filter, and date-range filter all narrow the grid, and
      the Badge "42", footer "Showing X–Y of N", and status bar counts update together.
- [ ] Sorting toggles per column with the header arrow; checkbox column + tri-state select-all
      drive the selection bar in and out; bulk Assign role / Deactivate mutate rows; bulk Delete
      shows the destructive AlertDialog ("Delete 2 users" confirm) and removes rows.
- [ ] Double-click edits Email (text) and Role (combo) in place; Enter commits, Esc cancels.
- [ ] Row kebab menu opens; Edit dialog prefills, Save persists, scrim/Esc dismiss; Add user
      appends; Export shows the toast.
- [ ] Pagination pages the filtered set; rows-per-page 8/16/32 re-pages; Table ↔ Cards switch
      renders the card grid from the same data.
- [ ] Both-theme captures (dark + light) of the main window and of the open edit dialog + delete
      AlertDialog, via the demo's capture-harness pattern; relative timestamps identical across
      runs (fixed clock anchor).
- [ ] No orphaned processes after run (`dotnet build-server shutdown`; kill spawned app host).
