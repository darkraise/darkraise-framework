# Code - design spec

The Code category renders source code as first-class content through **one control, `CodeDisplay`** — read-only by
default for snippets embedded in docs, demos, and settings pages, and a full editing surface when `ReadOnly` is set
false (or when built with the `View.CodeEditor` factory, which is the same control with editing enabled — there is no
separate editor class; the editing features live in the `CodeDisplay.*.cs` partials). It always sits on `SurfaceSunken`
(a recessed well, per §3.1 — code is content you look *into*, not a raised card), always draws its text in the
`FontFamilyMono` face (§4 — Cascadia Mono, fallback Consolas) at Body size 13px with a **1.5× line height** (code needs
more air than prose; 13px → 20px rows), and always draws its syntax colors from the shared nine-hue palette below. The
accent keeps its system meaning inside code too: `Primary` marks *current* (caret, selection, current find match,
selected completion row) and is never assigned to a syntax token kind.

## Syntax token palette

New token group `SyntaxTokens`, themed like every other token in §3 (reference values below; accent presets do NOT
alter them — syntax colors must stay stable across accent changes). The values are the **Visual Studio 2022 default
C# scheme**, so default highlighting reads the way a .NET developer expects. Every value holds ≥ 4.5:1 contrast against
both `SurfaceSunken` and `SurfaceBase` in its theme; verify before changing any value. Two light-mode VS defaults fall
under that floor on the near-white surfaces and are darkened minimally, same hue/saturation (noted below); the rest
ship verbatim.

| Token                | Kind          | Dark      | Light     | Notes                                        |
|----------------------|---------------|-----------|-----------|----------------------------------------------|
| `Syntax.Comment`     | Comment       | `#57A64A` | `#007F00` | VS green; regular weight, never italic (§11). Light nudged from VS `#008000` (4.4998→4.5577:1) |
| `Syntax.Keyword`     | Keyword       | `#569CD6` | `#0000FF` | VS blue — declaration / modifier keywords    |
| `Syntax.ControlKeyword` | ControlKeyword | `#C586C0` | `#8F08C4` | VS purple/magenta — control-flow keywords (`if`/`for`/`return`/…), distinct from ordinary keywords |
| `Syntax.String`      | String        | `#D69D85` | `#A31515` | VS string brown (dark) / dark red (light)    |
| `Syntax.Number`      | Number        | `#B5CEA8` | `#000000` | VS numeric literal                           |
| `Syntax.Type`        | Type          | `#4EC9B0` | `#23768E` | VS teal type. Light nudged from VS `#2B91AF` (3.1868→4.5378:1) |
| `Syntax.Function`    | Function      | `#DCDCAA` | `#795E26` | VS method name — khaki (dark) / brown (light)|
| `Syntax.Variable`    | Variable      | = `Foreground` | = `Foreground` | Identifiers are the "body text" of code |
| `Syntax.Operator`    | Operator      | `#B4B4B4` | `#57606E` | Between `Foreground` and `ForegroundMuted` (VS light has no distinct operator hue) |

**Nine hues, hard cap.** VS colours control-flow keywords (`if`/`for`/`return`/`await`/…) distinctly from declaration
keywords, so `ControlKeyword` is its own ninth hue rather than collapsing into `Keyword`. `Builtin` is the one
exception and is deliberately NOT part of this group: a host application registers the names of its runtime library
(`SyntaxTokenizers.RegisterKnownNames`) and those are coloured with an authored magenta carried by `SyntaxTheme` alone
— dark `#FF79C6` (8.04:1 on `SurfaceSunken`), light `#A01060` (6.72:1) — because VS 2022 has no builtin category to
borrow a hex from and widening `ThemeTokens.SyntaxTokens` would change every consumer of this table. Every remaining
`TokenKind` still maps onto the nine — more hues makes snippets noisy, not clearer:
`Tag` → Keyword · `DocComment` → Comment · `StringEscape`, `Regex` → Number · `Property` → Function ·
`Constant` → Number · `Punctuation` → Operator · `Attribute` → Type · `Preprocessor`, `Annotation` → Keyword ·
`Invalid` → `Destructive` base. Weight is 400 for all tokens — hierarchy comes from hue only.

Non-token editor colors reuse system tokens: gutter numbers `ForegroundSubtle` (active line `Foreground`), selection
`Primary` at 25% alpha, current line `Surface1`, indent guides `BorderSubtle`, whitespace glyphs `ForegroundSubtle` at
50%, bracket-match `Primary` at 14% fill behind the pair.

## CodeDisplay

### Purpose & when to use
`CodeDisplay` is the framework's code surface, spanning a **read-only ↔ editor capability axis** on one control.
Read-only (the default) it is a syntax-highlighted snippet block for documentation pages, demo "view source" popovers,
config previews, and API examples. With `ReadOnly` set false — the state the `View.CodeEditor` builder factory produces
— the same control becomes a full source editor: typing, selection, multi-caret, undo/redo, find/replace, completion,
signature help, diagnostics, inlay hints, and code lens (the editing features live in the `CodeDisplay.*.cs` partials;
there is no separate editor class). Use the read-only mode wherever code is shown but not edited; enable editing for
script consoles, template editors, config authoring, and IDE-like panes. Do NOT use it for a single inline identifier
inside a sentence (use a mono-styled `Label`), for streaming log output (use a read-only `Textarea` — logs are not
tokenizable source), or for a single-line expression (use a mono `TextBox`).

### Anatomy
**Shared (both modes):**
- **Container:** `SurfaceSunken` fill, 1px `Border` outline, `RadiusLg` corners for a read-only or embedded block — a
  full-bleed editor filling a pane drops the border and radius. Content clipped to the rounded rect.
- **Header strip (optional, auto-shown when a language chip or title is set):** `Cell` (32px) tall, `SurfaceHeader`
  fill, 1px `BorderSubtle` bottom hairline, `SpacingMd` horizontal padding. Left: language chip — 20px tall, `RadiusSm`,
  1px `BorderSubtle`, `SpacingSm` horizontal padding, Small (12px) `ForegroundMuted` text ("TypeScript", "C#"; sentence
  case except proper names). Right: copy button.
- **Copy button:** `CellSm` (24px) ghost icon button, 16px copy icon, `ForegroundMuted`. In the header when one exists;
  otherwise floats `SpacingSm` from the top-right corner over the code, hidden until the block is hovered or focused.
- **Gutter:** line numbers right-aligned in the `FontFamilyMono` face, `ForegroundSubtle` (active line `Foreground`);
  `SpacingMd` left padding, `SpacingSm` gap to the fold column. **Fold column:** 16px wide; 12px chevron glyphs
  (`ForegroundSubtle`) on foldable lines, shown only while the gutter is hovered — collapsed markers stay visible.
- **Code area:** `SpacingSm` (8px) top/bottom padding, `SpacingMd` left padding after the gutter; 20px line rows (13px
  mono × 1.5). A collapsed fold renders an inline `…` pill: `Surface2` fill, `RadiusSm`, `ForegroundMuted`, `SpacingXs`
  horizontal padding. Tokenized lines draw as one DirectWrite run per line.
- **Scrolling:** owns its viewport (so it can pin the gutter and virtualize) — the unified scrollbar strip when content
  exceeds `MaxHeight` or wraps off.

**Editing additions (when `ReadOnly` is false):**
- **Caret & current line:** the caret is a 2px `Primary` bar blinking at the OS rate only while focused; the current
  line is a full-width `Surface1` band behind the selection. Indent guides: 1px `BorderSubtle` verticals.
- **Selection:** `TextSelectionFill` (`Primary` at 60%, adapted per accent — design-system.md §3.4) (all carets' selections); on focus loss selections drop to `Surface3` (neutral,
  still visible). Occurrence highlights (word under caret): `Surface3` — neutral so they never compete with find.
- **Find/replace bar:** floats `SpacingSm` from the top-right inside the editor. `SurfaceOverlay`, 1px `Border`,
  `RadiusMd`, Raise 2 shadow, `SpacingSm` padding. One `CellSm` (24px) row: search input (min 200px), match counter
  Small `ForegroundMuted` ("3 of 14"), three 24px toggle buttons (match case / whole word / regex; checked = `Primary`
  14% fill + `Primary` icon), prev/next/close 24px icon buttons; a chevron expands the replace row beneath. Matches:
  `Primary` 14% fill; current match `Primary` 25% fill + 1px `Primary` outline.
- **Completion popup:** `SurfaceOverlay`, 1px `Border`, `RadiusLg`, Raise 2. Rows `CellSm` (24px): 16px kind icon
  (`ForegroundMuted`), mono 13px label (`Foreground`, filter-matched characters colored `Primary` — never bolded),
  right-aligned Small `ForegroundSubtle` detail. Width 260–480px, max 9 rows then scroll. Selected row: `Primary` 14%
  fill + `Foreground`. Optional docs flyout: 280px panel on the popup's outer edge, same surface, UI font Body 13.
- **Signature help:** single-row overlay above the caret line (below when clipped): `SurfaceOverlay`, `Border`,
  `RadiusMd`, Raise 2, `SpacingSm`/`SpacingMd` padding, mono 12px. Active parameter: `Primary` text on `Primary` 14%
  `RadiusSm` pill. Overload pager left: "1 of 3" Caption `ForegroundSubtle` with up/down chevrons.
- **Diagnostics:** 2px-amplitude squiggle under the exact span — `Destructive` (error), `Warning`, `Info`; hints use a
  1px dotted `ForegroundSubtle` underline. Marker strip: 6px rounded dot in the matching semantic color, one per line
  (highest severity wins); hover shows the message tooltip. Overview marks on the scrollbar strip: 2px ticks in the same
  colors; find matches tick in `Primary`.
- **Inlay hints:** inline pill in the text flow — mono Caption (11px), `ForegroundSubtle` on `Surface1`, `RadiusSm`,
  `SpacingXs` horizontal padding. Hints never receive squiggles or selection fill.
- **Code lens:** one 20px row above the symbol — UI font Caption (11px), `ForegroundMuted` links separated by
  `SpacingSm` gaps ("2 references", "Run test"); hover turns a link `Primary`; not part of text selection.
- **Sticky scroll:** up to 5 pinned scope headers at the top, editor surface + 1px `BorderSubtle` bottom hairline.
- **Minimap (optional):** 64px right strip; token-colored 2px blocks at 60% alpha; viewport lens `Surface3` at 50%.

### Variants & sizes
Both the read-only presentations and the editor mountings are configurations of the one control along its capability
axis:
- **Read-only — Default** — header + gutter + fold column; the docs-page standard.
- **Read-only — Bare** — no header, floating copy button, optional gutter off; for short 1–5 line fragments in cards.
- **Read-only — Compact** — 12px mono, `SpacingXs` vertical padding; for dense reference tables and popover "view code".
- **Read-only — Wrapped** — word wrap on, horizontal scrollbar off; for prose-adjacent snippets.
- **Editor — Embedded** (`ReadOnly` false; bordered, `RadiusMd`, typically 8–20 rows) — forms and dialogs; follows the
  input recipe.
- **Editor — Full-bleed** (fills a pane; no border, no radius) — the pane-filling workhorse; minimap and sticky scroll
  on by default here only.
- **Editor — Lean** (completion/lens/inlay/minimap off) — a fast highlighted scratchpad (expression editors, snippet
  fields).

### States
| State | Recipe |
|---|---|
| Rest | Container as above; read-only hides fold chevrons and the floating copy button; an editor's caret is hidden until focused. |
| Hover (block) | Reveals the floating copy button and fold chevrons, 90ms fade in / 140ms out. Container border unchanged — the block is not a button (an embedded editor steps its border to `BorderHover`). |
| Hover (copy/fold) | Copy button: `Surface2` fill, icon → `Foreground`. Chevron → `ForegroundMuted`. |
| Pressed | Copy button `Surface3`, instant in / 90ms out; editor sub-controls (find-bar buttons) `Surface3`. The text area itself has no pressed fill. |
| Focus-visible | Tabbable when scrollable or editable: 1px `BorderFocus` + 3px accent halo at 25% alpha (embedded); a full-bleed editor's caret + current-line band are the focus signal, no ring. Copy button and fold markers get the ring individually. |
| Selected | Text selection: `TextSelectionFill` behind the run; token colors unchanged. On focus loss (editor) → `Surface3`. |
| Disabled | Read-only: omit the block rather than disable it. Editor: content 45%, border `BorderSubtle`, caret hidden, no hover — distinct from read-only, which keeps full color, selection, and copy but shows no caret. |
| Invalid | Read-only: n/a — nothing to validate. Editor embedded in a form: `Destructive` 1px border + 12px destructive message with icon below, focus halo turns destructive. Content-level errors are squiggles, never a border change. |
| Busy | Skeleton: `Surface2` bars, `RadiusSm`, 12px tall, staggered widths (90/70/85/40/60%), one per line row. Language-service latency is silent — never block typing behind completion. |

### Motion
Copy/fold reveal: 90ms micro fade. Copy confirmation: icon cross-fades to a check in `Success` over 150ms, holds 2s,
reverts over 150ms. Fold/unfold: Unfold pattern — height eases 150ms with content clipped, chevron rotates in sync.
Editor overlays: completion Pops (fade + 0.98→1 scale from the caret) 150ms in / 90ms out, re-filtering re-renders with
no animation; signature help and diagnostic tooltips Pop 150ms; the find bar Slides from the top edge 180ms in / ~110ms
out. Smooth scroll eases 150ms and stops fully at rest. The caret blink is the one sanctioned loop (OS blink rate) and
pauses while typing. Squiggles never animate. A read-only snippet at rest is perfectly still. Reduced motion: reveals
and folds snap; the caret stops blinking.

### Content & copy
Copy button tooltip: "Copy code"; after copying: "Copied". Language chip shows the language's proper name, no version
numbers. Empty state (no code set): centered `ForegroundMuted` line "Nothing to show yet" — no icon, no button. Never
truncate code silently: prefer scroll or fold over ellipsis. Editor find bar: placeholders "Find" / "Replace"; counter
"3 of 14", zero matches reads "No results" in `ForegroundMuted` (the input never turns destructive — no match is not an
error); toggle tooltips "Match case", "Whole word", "Use regular expression". Completion detail text is type/namespace
only, ellipsis-truncated at the row edge. Lens labels are short verb or count phrases, sentence case. Diagnostic
messages state the problem then the fix: "Name 'foo' is not defined. Declare it or correct the spelling."

### Keyboard & accessibility
Read-only: Tab reaches the block (when scrollable), then the copy button; arrows/PageUp/PageDown scroll a focused block;
Ctrl+A selects all, Ctrl+C copies the selection (or everything when nothing is selected); Enter/Space on a fold marker
toggles it. Editing adds full caret movement (Ctrl+Arrow word-wise, Home/End with smart-home), Ctrl+Z / Ctrl+Y,
Tab / Shift+Tab indent, Ctrl+/ comment toggle, Alt+Up/Down move line, Ctrl+Enter open line; multi-caret (Ctrl+Alt+Up/Down
adds a caret, Ctrl+D selects the next occurrence, Alt+Click adds a caret, Esc collapses to one); find (Ctrl+F, Ctrl+H
replace, F3 / Shift+F3 next/previous, Esc closes and returns focus to the text); intelligence (Ctrl+Space completion,
Ctrl+Shift+Space signature help, F2 rename, Ctrl+. code actions, F8 next diagnostic). Overlays stack for Esc, innermost
first; focus always returns to the caret. Tab is consumed for indentation; Ctrl+M toggles "tab moves focus" so keyboard
users can escape, and the editor announces the mode change via its status row. All syntax tokens and popup text meet
4.5:1 on `SurfaceSunken`/`SurfaceOverlay`; the selection band's alpha adapts per accent so selected `Foreground` text still meets 4.5:1; severity is
never color-only (dot + squiggle + message text); fold state is never color-alone (the `…` pill marks collapsed regions).

**Font zoom.** `ZoomIn` / `ZoomOut` / `ResetZoom` step the font size by 1 DIP (reset: Body 13px). With
`WheelZoom` on, Ctrl+wheel (never with Alt, never horizontal) steps once per full notch; sub-notch deltas
accumulate and a reversal discards them. A host that keeps one size for every editor subscribes to
`ZoomRequested`, and the editor then raises the request instead of changing its own size. Ctrl+= / Ctrl+- /
Ctrl+0 belong to app zoom (`AppZoom`), never to the editor. The `VisualStudio2022` preset binds ZoomIn /
ZoomOut to Ctrl+Shift+. / Ctrl+Shift+, (Visual Studio's own chords); `Current` binds no zoom command.

### Do / Don't
- **Do** show the language chip on every multi-line snippet. **Don't** make the reader guess the language.
- **Do** cap height and scroll long snippets. **Don't** let a 200-line snippet push the page layout.
- **Do** use Wrapped for prose columns. **Don't** enable wrap and a horizontal scrollbar together.
- **Do** offer the Lean editor for small scratch fields. **Don't** embed a full-intelligence editor where a mono
  `TextBox` answers the need — and don't open an empty completion popup (suppress it and stay silent).
- **Do** mark editor errors with squiggle + gutter dot + overview tick. **Don't** tint whole lines red — background
  tints are reserved for selection, current line, and diff.
- **Do** debounce diagnostics until a typing pause. **Don't** flash squiggles mid-word on every keystroke.
- **Do** keep inlay hints quieter than code (`ForegroundSubtle` on `Surface1`) yet ≥ 4.5:1 — they are content too.
- **Do** keep the copy button one click, no menu. **Don't** add "copy with line numbers" variants — copy is verbatim
  code only.

### D2D notes
Clamp `RadiusLg`/`RadiusMd` and every pill/popup radius to `min(w,h)/2` before D2D. Tokenized lines render as one
DirectWrite run per line — never draw the full line then overlay recolored substrings (offset ghosting). Virtualize:
paint only visible lines, and never realize an off-screen hosted overlay. Use a single text-measurement API (mono,
weight 400 — the palette never bolds) for gutter, code, and inlay pills. Squiggles are per-width cached path geometries
translated per span, never rebuilt per frame; skeleton bars are static fills, no pulse loop. Caret blink and smooth
scroll run through `FrameScheduler` and must unschedule when unfocused/at rest (§11 continuous effects). Render the
minimap to a cached bitmap invalidated on edit/scroll-range change, not per frame. Shadow budget: at most three Raise 2
surfaces live at once (find bar + one popup + its docs flyout); code lens and sticky scroll use hairlines, not shadows.
Selection rects merge per line into single fills to keep quad count flat on large multi-caret selections.
