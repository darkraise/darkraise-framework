# Code - design spec

The Code category renders source code as first-class content: `CodeDisplay` for read-only snippets embedded in docs,
demos, and settings pages, and `CodeEditor` for full editing surfaces. Both share one foundation: code always sits on
`SurfaceSunken` (a recessed well, per §3.1 — code is content you look *into*, not a raised card), always uses the mono
family from §4 (Cascadia Mono, fallback Consolas) at Body size 13px with a **1.5× line height** (code needs more air
than prose; 13px → 20px rows), and always draws its syntax colors from the shared eight-hue palette below. The accent
keeps its system meaning inside code too: `Primary` marks *current* (caret, selection, current find match, selected
completion row) and is never assigned to a syntax token kind.

## Syntax token palette

New token group `SyntaxTokens`, themed like every other token in §3 (reference values below; accent presets do NOT
alter them — syntax colors must stay stable across accent changes). Every value holds ≥ 4.5:1 contrast against both
`SurfaceSunken` and `SurfaceBase` in its theme; verify before changing any value. Hues are deliberately offset from
the §3.4 semantic hues (string green is yellow-green, not Success green; number sand is not Warning amber) so
diagnostics never blend into code.

| Token             | Kind      | Dark      | Light     | Notes                                        |
|-------------------|-----------|-----------|-----------|----------------------------------------------|
| `Syntax.Comment`  | Comment   | `#8B949E` | `#67707C` | Quiet gray; regular weight, never italic (§11 measurement-mixing) |
| `Syntax.Keyword`  | Keyword   | `#C792EA` | `#7C3AED` | Violet — farthest hue from the teal accent   |
| `Syntax.String`   | String    | `#9ECE6A` | `#2E7D32` | Yellow-green, offset from `Success`          |
| `Syntax.Number`   | Number    | `#E5C07B` | `#8A5D00` | Sand, offset from `Warning`                  |
| `Syntax.Type`     | Type      | `#4DD0E1` | `#0E7490` | Cyan — adjacent to, never equal to, `Primary`|
| `Syntax.Function` | Function  | `#82AAFF` | `#1D4ED8` | Blue, offset from `Info`                     |
| `Syntax.Variable` | Variable  | = `Foreground` | = `Foreground` | Identifiers are the "body text" of code |
| `Syntax.Operator` | Operator  | `#B8C0CC` | `#57606E` | Between `Foreground` and `ForegroundMuted`   |

**Eight hues, hard cap.** Every other `TokenKind` maps onto these — more hues makes snippets noisy, not clearer:
`ControlKeyword`, `Tag` → Keyword · `DocComment` → Comment · `StringEscape`, `Regex` → Number · `Property` → Function ·
`Constant` → Number · `Punctuation` → Operator · `Attribute` → Type · `Preprocessor`, `Annotation` → Keyword ·
`Invalid` → `Destructive` base. Weight is 400 for all tokens — hierarchy comes from hue only.

Non-token editor colors reuse system tokens: gutter numbers `ForegroundSubtle` (active line `Foreground`), selection
`Primary` at 25% alpha, current line `Surface1`, indent guides `BorderSubtle`, whitespace glyphs `ForegroundSubtle` at
50%, bracket-match `Primary` at 14% fill behind the pair.

## CodeDisplay

### Purpose & when to use
Read-only, syntax-highlighted snippet block for documentation pages, demo "view source" popovers, config previews, and
API examples. Use whenever code is shown but not edited. Do NOT use for editable code (use `CodeEditor`), for a single
inline identifier inside a sentence (use a mono-styled `Label`), or for streaming log output (use a read-only
`Textarea` — logs are not tokenizable source).

### Anatomy
- **Container:** `SurfaceSunken` fill, 1px `Border` outline, `RadiusLg` corners. Content clipped to the rounded rect.
- **Header strip (optional, auto-shown when a language chip or title is set):** `Cell` (32px) tall, `SurfaceHeader`
  fill, 1px `BorderSubtle` bottom hairline, `SpacingMd` horizontal padding. Left: language chip — 20px tall,
  `RadiusSm`, 1px `BorderSubtle`, `SpacingSm` horizontal padding, Small (12px) `ForegroundMuted` text ("TypeScript",
  "C#"; sentence case except proper names). Right: copy button.
- **Copy button:** `CellSm` (24px) ghost icon button, 16px copy icon, `ForegroundMuted`. Lives in the header when one
  exists; otherwise floats `SpacingSm` from the top-right corner over the code and is hidden until the block is
  hovered or focused.
- **Gutter:** line numbers right-aligned in the code font, `ForegroundSubtle`; `SpacingMd` left padding, `SpacingSm`
  gap to the fold column. **Fold column:** 16px wide; 12px chevron glyphs (`ForegroundSubtle`) on foldable lines,
  shown only while the gutter is hovered — except collapsed markers, which stay visible. `SpacingSm` gap to code.
- **Code area:** `SpacingSm` (8px) top/bottom padding, `SpacingMd` left padding after the gutter. A collapsed fold
  renders an inline `…` pill: `Surface2` fill, `RadiusSm`, `ForegroundMuted`, `SpacingXs` horizontal padding.
- **Scrolling:** owns its viewport; unified scrollbar strip when content exceeds `MaxHeight` or wraps off.

### Variants & sizes
- **Default** — header + gutter + fold column; the docs-page standard.
- **Bare** — no header, floating copy button, optional gutter off; for short 1–5 line fragments inside cards.
- **Compact** — 12px mono, `SpacingXs` vertical padding; for dense reference tables and popover "view code" panes.
- **Wrapped** — word wrap on, horizontal scrollbar off; for prose-adjacent snippets where sideways scroll is hostile.

### States
| State | Recipe |
|---|---|
| Rest | Container as above; fold chevrons hidden; floating copy button hidden. |
| Hover (block) | Reveals floating copy button and fold chevrons, 90ms fade in / 140ms out. Container border unchanged — the block itself is not a button. |
| Hover (copy/fold) | Copy button: `Surface2` fill, icon → `Foreground`. Chevron → `ForegroundMuted`. |
| Pressed | Copy button `Surface3`, instant in / 90ms out. |
| Focus-visible | Block is tabbable when scrollable: 1px `BorderFocus` + 3px accent halo at 25% alpha. Copy button and fold markers get the same ring individually. |
| Selected | Text selection: `Primary` at 25% alpha behind the run; token colors unchanged. |
| Disabled | Not applicable — omit the block instead of disabling it. |
| Invalid | Not applicable — a read-only snippet has nothing to validate; content-level errors belong to `CodeEditor` diagnostics. |
| Busy | Skeleton: 5 `Surface2` bars, `RadiusSm`, 12px tall, staggered widths (90/70/85/40/60%), one per line row. |

### Motion
Copy/fold reveal: 90ms micro fade. Copy confirmation: icon cross-fades to a check in `Success` over 150ms, holds 2s,
reverts over 150ms. Fold/unfold: Unfold pattern — height eases 150ms with content clipped, chevron rotates in sync.
No other motion; a snippet at rest is perfectly still.

### Content & copy
Copy button tooltip: "Copy code"; after copying: "Copied". Language chip shows the language's proper name, no version
numbers. Empty state (no code set): centered `ForegroundMuted` line "Nothing to show yet" — no icon, no button.
Never truncate code silently: prefer scroll or fold over ellipsis.

### Keyboard & accessibility
Tab reaches the block (when scrollable), then the copy button. Arrows/PageUp/PageDown scroll a focused block;
Ctrl+A selects all, Ctrl+C copies the selection (or everything when nothing is selected). Enter/Space on a fold
marker toggles it. All syntax tokens meet 4.5:1 on `SurfaceSunken`; selection alpha stays ≤ 25% so selected text
still meets 4.5:1. Fold state is never conveyed by color alone — the `…` pill marks collapsed regions.

### Do / Don't
- **Do** show the language chip on every multi-line snippet. **Don't** make the reader guess the language.
- **Do** cap height and scroll long snippets. **Don't** let a 200-line snippet push the page layout.
- **Do** keep the copy button one click, no menu. **Don't** add "copy with line numbers" variants — copy is verbatim code only.
- **Do** use Wrapped for prose columns. **Don't** enable wrap and a horizontal scrollbar together.
- **Do** use a read-only `Textarea` for logs. **Don't** feed non-source text through the tokenizer as PlainText just to get a dark box.

### D2D notes
Clamp `RadiusLg` to `min(w,h)/2` before D2D. Tokenized lines render as one DirectWrite run sequence per line — never
draw the full line then overlay recolored substrings (offset ghosting). Virtualize: paint only visible lines. Use a
single text-measurement API (mono, weight 400) for gutter and code. Skeleton bars are static fills, no pulse loop.

## CodeEditor

### Purpose & when to use
Full source editor: typing, selection, multi-caret, undo/redo, find/replace, completion, signature help, diagnostics,
inlay hints, and code lens. Use for script consoles, template editors, config authoring, and IDE-like panes. Do NOT
use for read-only display (use `CodeDisplay`), single-line expressions (use a mono `TextBox`), or free-form notes
(use `Textarea`).

### Anatomy
- **Two mountings.** *Embedded* (in a form/card): `SurfaceSunken` fill, 1px `Border`, `RadiusMd` — it follows the
  input recipe. *Full-bleed* (fills a pane): `SurfaceSunken`, no border, no radius.
- **Gutter, left to right:** marker strip 16px (diagnostic dots, breakpoint affordances) → line numbers
  (`ForegroundSubtle`, current line `Foreground`, right-aligned) → fold column 16px → `SpacingSm` gap to text.
- **Text area:** 20px line rows (13px mono × 1.5). Caret: 2px `Primary` bar, blinks at the OS caret rate, only while
  focused. Current line: full-width `Surface1` band behind selection. Indent guides: 1px `BorderSubtle` verticals.
- **Selection:** `Primary` at 25% alpha; when the editor loses focus, selections drop to `Surface3` (neutral, still
  visible). Occurrence highlights (word under caret): `Surface3` fill — neutral so they never compete with find.
- **Find/replace bar:** floats `SpacingSm` from the top-right inside the editor. `SurfaceOverlay`, 1px `Border`,
  `RadiusMd`, Raise 2 shadow, `SpacingSm` padding. One `CellSm` (24px) row: search input (min 200px), match counter
  Small `ForegroundMuted` ("3 of 14"), three 24px toggle icon buttons (match case / whole word / regex; checked =
  `Primary` 14% fill + `Primary` icon), prev/next/close 24px icon buttons. A chevron expands the replace row beneath.
  Matches: `Primary` 14% fill; current match `Primary` 25% fill + 1px `Primary` outline.
- **Completion popup:** `SurfaceOverlay`, 1px `Border`, `RadiusLg`, Raise 2 shadow. Rows `CellSm` (24px): 16px kind
  icon (`ForegroundMuted`), mono 13px label (`Foreground`, filter-matched characters colored `Primary` — never
  bolded), right-aligned Small `ForegroundSubtle` detail. Width 260–480px, max 9 rows then scroll. Selected row:
  `Primary` 14% fill + `Foreground`. Optional docs flyout: 280px panel on the popup's outer edge, same surface and
  elevation, UI font Body 13.
- **Signature help:** single-row overlay above the caret line (below when clipped): `SurfaceOverlay`, `Border`,
  `RadiusMd`, Raise 2, `SpacingSm`/`SpacingMd` padding, mono 12px. Active parameter: `Primary` text on `Primary` 14%
  `RadiusSm` pill. Overload pager left: "1 of 3" Caption `ForegroundSubtle` with up/down chevrons.
- **Diagnostics:** 2px-amplitude squiggle under the exact span — `Destructive` (error), `Warning`, `Info`; hints use
  a 1px dotted `ForegroundSubtle` underline. Marker strip: 6px rounded dot in the matching semantic color, one per
  line (highest severity wins); hover shows the message tooltip. Overview marks on the scrollbar strip: 2px ticks in
  the same colors; find matches tick in `Primary`.
- **Inlay hints:** inline pill in the text flow — mono Caption (11px), `ForegroundSubtle` on `Surface1`, `RadiusSm`,
  `SpacingXs` horizontal padding. Hints never receive squiggles or selection fill.
- **Code lens:** one 20px row above the symbol — UI font Caption (11px), `ForegroundMuted` links separated by
  `SpacingSm` gaps ("2 references", "Run test"); hover turns a link `Primary`; not part of text selection.
- **Sticky scroll:** up to 5 pinned scope headers at the top, editor surface + 1px `BorderSubtle` bottom hairline.
- **Minimap (optional):** 64px right strip; token-colored 2px blocks at 60% alpha; viewport lens `Surface3` at 50%.

### Variants & sizes
- **Embedded** — bordered, `RadiusMd`, typically 8–20 rows tall; forms and dialogs.
- **Full-bleed** — pane-filling workhorse; minimap and sticky scroll on by default here only.
- **Lean** — completion/lens/inlay/minimap off; a fast highlighted scratchpad (expression editors, snippet fields).

### States
| State | Recipe |
|---|---|
| Rest | Embedded: 1px `Border`. Caret hidden until focused. |
| Hover | Embedded: `BorderHover`. Gutter hover reveals fold chevrons (90ms). Interactive sub-parts (lens links, find-bar buttons) follow §6 individually. |
| Pressed | Sub-controls only (find-bar buttons `Surface3`, instant in / 90ms out); the text area itself has no pressed fill. |
| Focus-visible | Embedded: 1px `BorderFocus` + 3px accent halo at 25% alpha on keyboard focus; mouse focus shows caret only. Full-bleed: caret + current-line band are the focus signal; no ring. |
| Selected | `Primary` 25% alpha (all carets' selections); unfocused → `Surface3`. |
| Disabled | Content at 45% opacity, border `BorderSubtle`, caret hidden, no hover. Distinct from read-only: read-only keeps full color, selection, and copy but no caret — and should usually be `CodeDisplay` instead. |
| Invalid | Embedded in a form: `Destructive` 1px border + 12px destructive message with icon below; focus halo turns destructive. Content-level errors are squiggles, never a border change. |
| Busy | Document loading: `CodeDisplay`-style skeleton lines. Language-service latency is silent — never block typing behind completion. |

### Motion
Completion: Pop (fade + 0.98→1 scale from the caret) 150ms in, 90ms out; re-filtering while open re-renders with no
animation. Signature help and diagnostic tooltips: Pop 150ms. Find bar: Slide from the top edge, 180ms in, ~110ms
out. Fold: Unfold 150ms. Smooth scroll eases over 150ms and stops fully at rest. Caret blink is the one sanctioned
loop (OS blink rate) and pauses while typing. Squiggles never animate.

### Content & copy
Find bar placeholders: "Find" / "Replace". Counter: "3 of 14"; zero matches: counter reads "No results" in
`ForegroundMuted` — the input never turns destructive (no match is not an error). Toggle tooltips: "Match case",
"Whole word", "Use regular expression". Completion detail text is type/namespace only, truncated with ellipsis at the
row edge. Lens labels are short verb or count phrases ("Run test", "2 references"), sentence case. Diagnostic
messages state the problem then the fix: "Name 'foo' is not defined. Declare it or correct the spelling."

### Keyboard & accessibility
Editing: full caret movement, Ctrl+Arrow word-wise, Home/End with smart-home, Ctrl+Z / Ctrl+Y, Tab / Shift+Tab
indent, Ctrl+/ comment toggle, Alt+Up/Down move line, Ctrl+Enter open line. Multi-caret: Ctrl+Alt+Up/Down adds a
caret vertically, Ctrl+D selects the next occurrence, Alt+Click adds a caret; Esc collapses to one caret.
Find: Ctrl+F, Ctrl+H replace, F3 / Shift+F3 next/previous, Esc closes and returns focus to the text. Intelligence:
Ctrl+Space completion, Ctrl+Shift+Space signature help, F2 rename, Ctrl+. code actions, F8 next diagnostic. Overlays
stack for Esc: innermost popup closes first; focus always returns to the caret. Tab is consumed for indentation;
Ctrl+M toggles "tab moves focus" so keyboard users can escape — the editor announces the mode change via its status
row. All popup text meets 4.5:1 on `SurfaceOverlay`; severity is never color-only (dot + squiggle + message text).

### Do / Don't
- **Do** keep completion under 10 visible rows. **Don't** open an empty completion popup — suppress it and stay silent.
- **Do** mark errors with squiggle + gutter dot + overview tick. **Don't** tint whole lines red — background tints are reserved for selection, current line, and diff.
- **Do** debounce diagnostics until a typing pause. **Don't** flash squiggles mid-word on every keystroke.
- **Do** keep inlay hints visually quieter than code (`ForegroundSubtle` on `Surface1`). **Don't** let hints pass 4.5:1 *below* — they are content too and must stay legible.
- **Do** offer Lean for small scratch fields. **Don't** embed a full-intelligence editor where a mono `TextBox` answers the need.

### D2D notes
Caret blink and smooth scroll run through `FrameScheduler` and must unschedule when unfocused/at rest (§11 continuous
effects). Squiggles are per-width cached path geometries, translated per span — never rebuilt per frame. Render the
minimap to a cached bitmap invalidated on edit/scroll-range change, not per frame. Shadow budget: at most three
Raise 2 surfaces live at once (find bar + one popup + its docs flyout); code lens and sticky scroll use hairlines,
not shadows. One measurement API for gutter, text, and inlay pills (mono, weight 400 — the palette never bolds).
Clamp pill and popup radii before D2D. Selection rects merge per line into single fills to keep quad count flat on
large multi-caret selections.
