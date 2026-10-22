# Showcase app: Code editor

Track: Win32UI SHOWCASE APPS · Mockup: `#showcase-code-editor` · Project: `samples/Darkraise.Win32UIShowcase`
Folder/namespace: `Darkraise.Win32UIShowcase.CodeEditor`

## 1. Purpose

An IDE-style window that puts `CodeDisplay` at hero scale inside a real shell: a menu title bar,
an icon activity rail, a file-explorer TreeView, document tabs, and a status bar. The user sees a
small "Darkraise Studio" editing `CodeEditor.cs` — syntax-highlighted C# with an error squiggle,
inlay hints, a code lens, a live completion popup with signature help, a docked find/replace bar
with two highlighted matches, and a caret whose position ticks in the status bar. Typing, searching,
folding, tab switching, and file navigation all really work; git decorations and the source-control
panel are dressing.

## 2. Anatomy

Window: 1200×760 default, min 900×600, resizable, opened NON-modal from the launcher via
`new CodeEditorWindow().Show()` (multi-window; `ShutdownMode.OnLastWindowClose` already configured
by the launcher app).

Root layout — `DockLayout` on the window content:

| Region | Dock | Size | Composition |
|---|---|---|---|
| Title bar | Top | 36px strip | `WindowTitleBar` "Menu title bar" variant (window-shell.md §WindowTitleBar): `Icon` = 18px app mark (rounded Panel, Primary gradient fill, "D" glyph — mockup `.ce-appicon`), `TitleVisible = false`, `Content` = DockLayout: `Menu` bar docked left + centered title label docked fill |
| Status bar | Bottom | 24px (`CellSm`, per window-shell.md §StatusBar pattern; mockup draws 26 — the doc wins) | Composed `Panel` (SurfaceHeader, 1px BorderSubtle top) with cell controls, see §3 |
| Activity rail | Left | 48px | `Sidebar` permanently collapsed: `IsCollapsed = true`, `CollapsedWidth = 48`, `ShowCollapseToggle = false`, one `SidebarSection` of icon-only `SidebarItem`s + footer settings item |
| Explorer | Left | 224px | `Panel` (SurfaceSidebar, 1px BorderSubtle right): 34px header row + `TreeView` fill |
| Main | Fill | — | `TabControl` (Underline, Top); each tab's content = the editor column |

Editor column (per document): a single `CodeDisplay` filling the tab content.
The breadcrumb bar is NOT a separate control — `CodeDisplay.ShowBreadcrumbs = true` paints it
internally at the top of the editor (24px, per `CodeDisplay.Outline.cs`; mockup shows 30 — accept 24).
The find/replace bar is also internal (`FindReplaceBar` docked top-right, opened via Ctrl+F /
`ShowFindBar()`), as are completion, signature help, folding, diagnostics, inlay hints, and the
code lens.

Explorer header (mockup `.ce-explorer-head`): Label "Explorer" (11px/600, ForegroundMuted) +
three 24px ghost icon buttons (new file, collapse folders, more). "Collapse folders" works
(collapses all tree nodes); the other two are inert dressing (disabled tooltips OK).

## 3. Control inventory

| Mockup element (CSS class) | Win32UI control | Variant / props |
|---|---|---|
| `.titlebar` | `WindowTitleBar` | Custom `Icon` control, `TitleVisible=false`, `Content` slot |
| `.ce-menu` | `Menu` + `MenuItem` | Roots: File, Edit, Selection, View, Go, Run, Help; real `MenuPopup` dropdowns |
| `.ce-wintitle` | `Label` + small `Icon` | "CodeEditor.cs · Darkraise.Win32UI", ForegroundSubtle 12px, `IsHitTestVisible=false` (preserves HTCAPTION drag), centered in the content slot |
| `.caption-buttons` | `SystemCaptionButton` ×3 | Built into `WindowTitleBar` (`ShowSystemButtons`) |
| `.ce-rail-item` | `SidebarItem` | `IconKind` only (collapsed = square + tooltip); Explorer item `IsActive=true` (1px Primary border + SelectionFill marker per design-system.md §2) |
| `.ce-rail-badge` | `Badge` | Overlay mode: `Child` = the source-control `SidebarItem`, `Position` = TopRight, `Text="3"`, Primary fill |
| Rail settings item | `SidebarItem` in `Sidebar.Footer` | IconKind.Settings |
| `.ce-tree` / `.ce-tree-item` | `TreeView` + `TreeNode` | 24px rows; folder/file `Icon` (`IconKind.Folder`/`FileCode`/`File`/`FileText`); selected file = current-item marker (TreeView built-in selection) |
| `.ce-git` (M / U) | `TreeDecoration.Muted("M")` in `TreeNode.TrailingDecorations` | Mono 11px muted trailing text |
| `.ce-tabstrip` / `.ce-tab` | `TabControl` | `Variant = TabVariant.Underline`, `Position = Top`, `CloseOnMiddleClick`, `CanReorderTabs`; overflow `TabOverflowMode.Menu` |
| Tab header (icon + name + dot/close) | `TabItem` | `Icon = IconKind.FileCode`; dirty state via `HeaderTemplate` (icon + label + dot when dirty, close button when clean — see §5) |
| `.ce-tab-actions` (split / more) | — | GAP G3: no trailing-actions slot on TabControl; omit split-editor, overflow menu covers "more" |
| `.ce-crumbs` | `CodeDisplay.ShowBreadcrumbs = true` | Fed by an `IDocumentSymbolProvider` (namespace → class → method from caret) |
| `.ce-editor` / `.code-lines` | `CodeDisplay` | `ReadOnly=false`, `Language=CodeLanguage.CSharp`, `ShowLineNumbers=true`, `HighlightCurrentLine=true`, `ShowBorder=false` (framed by shell), folding on (default), `BracketColorization=true` |
| `.sq-err` squiggle | `CodeDisplay.SetDiagnostics(...)` | `Diagnostic { Line=33→index, Severity=Error, Message="The name 'evt' does not exist..." }` |
| `.diag-dot` gutter dot | — | GAP G2: no diagnostic gutter marker; squiggle + hover + status counts carry it |
| `.inlay` (`offset:`, `above:`) | `AddInlayHintProvider` | Custom provider emitting parameter-name hints on the two seeded call sites |
| `.lens` (3 references · 2 tests) | `AddCodeLensProvider` | `ICodeLensProvider` returning two lenses above `OnKeyDown`; commands show a `Toast` stub |
| `.find-bar` | Built-in `FindReplaceBar` | `ShowFindBar()` on open; Aa/ab/.* toggles, count, prev/next, replace row — all built in |
| `.match` / `.match.current` | CodeDisplay search highlights | `HighlightFill` tokens (design-system.md §3.6) — built in |
| `.sel` selection + `.caret` ×2 | CodeDisplay selection + multi-caret | Second caret via `AddCaretBelow()` seeding is NOT persisted — multi-caret is a live interaction (Ctrl+Alt+Down), not seeded state |
| `.completion` + `.sig-help` | Built-in completion + signature help popups | `AddCompletionProvider` (custom "KeyEventArgs members" provider: Key/KeyChar/KeyCode/KeyData/KeyValue with `Detail` type column) + `AddSignatureHelpProvider` |
| `.overview` ruler ticks | — | GAP G1: use `ShowMinimap=true` instead (no ticks) |
| `.ce-statusbar` / `.ce-sb-item` | Composed `Panel` + custom StatusCell controls | Per window-shell.md §StatusBar: cells are flat hover buttons (Surface2 hover); mono font for "Ln 46, Col 30" |
| Status spinner | `Spinner` | `SpinnerSize` smallest, Muted variant + Label "Running code analysis…"; time-boxed (see §5) |
| Status bell | `NotificationBell` | Inert (no notifications seeded) |

All colors/sizes come from `ThemeTokens` — no literal colors anywhere except the app-mark gradient
(Primary → Primary.Pressed, both tokens).

## 4. Data model + seed data

Plain records in `CodeEditor/Model/`, seeded in code (no files read, fully deterministic — no RNG
needed at all):

- `WorkspaceNode(string Name, bool IsFolder, string? GitMark, IReadOnlyList<WorkspaceNode> Children)`
  — tree exactly as mocked: `Darkraise.Win32UI/` → `src/` → `Controls/` (Button.cs, CheckBox.cs,
  **CodeEditor.cs [M, selected]**, ComboBox.cs), `Graphics/` → `Direct2D/` (collapsed) +
  ThemeRenderer.cs [U], `Theming/` (collapsed), Window.cs [M], `tests/` (collapsed),
  Darkraise.Win32UI.csproj, README.md. 3 git-marked files ⇒ rail badge "3".
- `SeedDocument(string FileName, string Code, string? Baseline)` — 4 documents matching the tabs:
  `CodeEditor.cs` (dirty), `CompletionSession.cs` (dirty), `InputRouter.cs`, `ThemeRenderer.cs`.
  `CodeEditor.cs` content = a ~60-line C# class containing the mocked `OnKeyDown` method verbatim
  (lines land so the method sits at lines 28–48). Other three documents = short plausible C#
  (20–40 lines each) — const strings in `SeedData.cs`.
  Dirty = `Code != Baseline`; baselines differ by one line so the built-in change gutter
  (`SetBaseline`) also lights up, echoing the git "M".
- Diagnostics seed (on CodeEditor.cs): 1 Error at `evt` (line 33) + 2 Warnings in
  CompletionSession.cs ⇒ status bar "⊗ 1 ⚠ 2".
- Completion seed: provider over identifier prefix "Ke" inside `KeyEventArgs` receiver → the 5
  mocked members with `Detail` = type names. Signature seed: `Complete` →
  `SignatureHelp { Label = "Complete(KeyEventArgs source, bool auto = true)", Parameters = [...] }`.
- Symbol seed: an `IDocumentSymbolProvider` with a tiny hand-rolled outline per document
  (namespace / class / methods with line ranges) so breadcrumbs and Ctrl+Shift+O work.

## 5. Interactions — working vs dressing

WORKS (must be demonstrably functional):
1. **Editing** — `ReadOnly = false`: typing, Enter auto-indent, undo/redo, line ops, comment
   toggle. Editing flips the document dirty ⇒ tab header dot appears (StateChanged → compare to
   baseline → rebuild header).
2. **Completion + signature help** — typing `e.Ke` inside the seeded method opens the completion
   popup with the 5 members; typing `Complete(` shows signature help with the active parameter
   pill. Both are built-in sessions, not painted fakes.
3. **Find/replace** — Ctrl+F opens the docked bar pre-filled with "session" (call
   `ShowFindBar()` + set query on first open so the capture matches the mockup: "1 of 2");
   toggles, F3/Shift+F3, replace, close all work.
4. **Folding** — gutter chevrons collapse/expand regions; Ctrl+Shift+[ etc.
5. **Multi-caret** — Ctrl+Alt+Up/Down adds carets; Esc collapses. (The mockup's second caret is
   an invitation to try it, not seeded state.)
6. **Tabs** — click to switch (each tab hosts its own `CodeDisplay`, state preserved), close via
   ×/middle-click (dirty tabs: close button appears on hover in the custom header; no
   confirm-save dialog — closing discards, acceptable for a showcase), drag to reorder.
7. **Tree navigation** — expand/collapse folders; clicking a `.cs` file opens (or activates) its
   tab; files without seed content open a small readonly placeholder document. "Collapse
   folders" header button works.
8. **Activity rail** — clicking an item moves the current-item marker; Explorer shows the tree;
   Search/Source control/Run/Extensions swap the 224px panel to a simple empty-state panel
   (icon + "No results yet"-style line each, per design voice). Settings item opens the shared
   `ThemeSettings` popover (free theming demo).
9. **Menu bar** — real dropdowns. Wired: File→Save (baseline := code, dot clears), View→Minimap /
   Whitespace / Word wrap / Indent guides (toggle editor props), View→Theme (light/dark toggle),
   Help→About (`AlertDialog`). Everything else: present but disabled (proper 45% disabled state).
10. **Status bar** — "Ln 46, Col 30" live from `CaretLine`/`CaretColumn` on `StateChanged`
    (mono font); problems cell recomputes from diagnostics; spinner cell shows for ~4s after
    launch ("Running code analysis…"), then the cell fades out and diagnostics publish — causality
    per design-system.md §7 motion. Branch / Spaces / UTF-8 / CRLF / C# cells: hover feedback only.
11. **Breadcrumbs** — follow the caret through the seeded symbol outline; clicking a crumb opens
    the built-in symbol dropdown (CodeDisplay behavior).

DRESSING (static, no behavior):
- Git letters in the tree, rail badge count, branch name.
- "New file" / "More actions" explorer buttons; split-editor concept (omitted, see G3).
- Run/Go menu roots (disabled items), notification bell.

## 6. MVVM shape

View-first, per the track architecture: this app is composition-heavy with little bindable state.
- `CodeEditor/CodeEditorWindow.cs` — the `Window` subclass; builds the shell with the `View.*`
  fluent API; owns the `TabControl`, `TreeView`, `Sidebar`, status cells.
- `CodeEditor/EditorWorkspace.cs` — non-visual state: seed documents, open-tab list, dirty
  tracking, diagnostics publisher, the fake analysis timer. Raises plain C# events the window
  subscribes to. No `DarkraiseScreen`, no ViewLocator — document this in the launcher spec's
  matrix as the intentional view-first example.
- `CodeEditor/SeedData.cs`, `Model/*.cs`, `Providers/*.cs` (completion, signature, symbols,
  inlay, code lens — small pure classes, unit-testable without HWND).
- AOT-safe: no reflection; providers registered explicitly.

## 7. Theming

- Syntax colors: the built-in `SyntaxTokens` group (docs/win32ui/design/code.md §Syntax token
  palette) already themes light/dark exactly as the mockup's `--syn-*` values — set
  `SyntaxTheme = null` (default) and do nothing. Verify both themes in captures.
- Editor sits on `SurfaceSunken`; tab strip/status bar on `SurfaceHeader`; rail/explorer on
  `SurfaceSidebar` — all default control behavior, no overrides.
- The only custom-painted brand element is the 18px titlebar app mark (Primary gradient).

## 8. GAPS

- **G1 — Overview ruler with diagnostic/match ticks** (`.overview`): CodeDisplay has no 8px
  tick ruler. Evidence: searched `CodeDisplay*.cs` for overview/ruler — only `ShowMinimap`
  (scaled line bars + viewport lens, `CodeDisplay.Rendering.cs:923`) and column `Rulers`.
  Minimal approach: ship with `ShowMinimap = true` as the overview affordance and add
  diagnostic/search tick painting to the minimap strip as a small framework follow-up
  (`ShowMinimapMarks`), not in this app's scope.
- **G2 — Diagnostic gutter dot** (`.diag-dot`): diagnostics render squiggles, hover cards, and
  severity colors (`CodeDisplay.Diagnostics.cs`) but no per-line gutter marker. Evidence:
  grep for Dot/gutter-marker in the Diagnostics partial — only the change (diff) gutter.
  Minimal approach: rely on squiggle + status counts; optional follow-up `ShowDiagnosticGutter`
  reusing the existing gutter column.
- **G3 — Tab strip trailing actions** (`.ce-tab-actions`): `TabControl` has no trailing-content
  slot (checked `TabControl.cs` public surface; overflow is `TabOverflowMode.Scroll|Menu`).
  Minimal approach: drop the split-editor button (pure dressing), let `TabOverflowMode.Menu`
  provide the "more" affordance. A `TabControl.TrailingContent` slot is a reasonable post-1.0
  item if other showcases need it.
- **G4 — Signature-help pager** ("1 of 2" chevrons): `ISignatureHelpProvider` returns a single
  `SignatureHelp` (no overload list — `ISignatureHelpProvider.cs`). Minimal approach: seed one
  signature, no pager. Multi-signature support is a framework follow-up.
- **Not gaps** (verified existing): menu bar (`Menu`/`MenuItem`), titlebar content slot
  (`WindowTitleBar.Content`), collapsed icon rail (`Sidebar.IsCollapsed` + `CollapsedWidth`),
  overlay count badge (`Badge.Child` + `Position`), tree trailing git text
  (`TreeNode.TrailingDecorations` + `TreeDecoration.Muted`), breadcrumbs
  (`CodeDisplay.ShowBreadcrumbs` + `IDocumentSymbolProvider`), find bar, inlay hints, code
  lens, completion `Detail` column, change gutter (`SetBaseline`), caret Ln/Col
  (`CaretLine`/`CaretColumn` + `StateChanged`), status-bar pattern (window-shell.md §StatusBar).

## 9. Acceptance checklist

- [ ] `dotnet build` of the showcase project succeeds; AOT publish profile still compiles.
- [ ] Launcher card opens the Code editor in its own non-modal window; closing it returns to a
      live launcher (no app exit).
- [ ] Window shows menu title bar (menu left, muted centered title, caption buttons work,
      empty strip area drags the window).
- [ ] Tree: expand/collapse; clicking CheckBox.cs opens a new tab; CodeEditor.cs shows the
      current-item marker and "M" decoration.
- [ ] Tabs: switch, reorder, middle-click close; editing CodeEditor.cs shows the dirty dot;
      File→Save clears it.
- [ ] Editor: C# highlighting, error squiggle at `evt` with hover message, inlay hints on the
      two call sites, "3 references · 2 tests" lens row, folding chevrons work.
- [ ] Typing `e.Ke` opens completion with 5 typed members; Enter inserts; `Complete(` shows
      signature help with the first parameter highlighted.
- [ ] Ctrl+F opens find bar; "session" yields "1 of 2"; F3 cycles; replace works.
- [ ] Status bar: Ln/Col tracks the caret; problems shows 1 error + 2 warnings after the ~4s
      spinner completes; hover feedback on cells.
- [ ] Rail: marker moves between items; badge "3" on source control; settings opens ThemeSettings.
- [ ] Captures: whole window in dark AND light themes (theme toggle via View menu), plus one
      capture with completion+signature open matching the mockup composition.
- [ ] No hardcoded colors outside tokens (DRUI020 clean); suite still green.
