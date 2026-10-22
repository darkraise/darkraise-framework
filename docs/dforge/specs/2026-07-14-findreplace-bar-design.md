# CodeDisplay find/replace bar — design (Phase 7.9, finding C-4)

Status: accepted 2026-07-14 (controller design off the 7.9 recon). Normative acceptance contract:
docs/win32ui/design/code.md — anatomy (:78-82), motion (:132), keyboard (:151-153), copy (:140-142).
This doc records mechanism decisions; the contract governs recipes/values.

## What exists (recon-verified)

The search ENGINE is complete and pinned (CodeDisplay.Search.cs, 700 lines: Find(query, case, word,
regex)/FindNext/FindPrevious/ClearSearch/Replace/ReplaceAll/MatchCount/CurrentMatchIndex;
CodeDisplaySearchTests). Match PAINTING is conformant and pinned (HighlightFill non-current,
Primary@25%+outline current — CodeDisplayFindMatchRenderingTests). But NO bar UI exists: Ctrl+F/Ctrl+H
only raise FindRequested/ReplaceRequested (Input.cs:687-695); editor Esc merely calls ClearSearch
(:717-719); every host hand-assembles a bar (the demo builds a STATIC external row of
TextBox+CheckBoxes ABOVE the editor, CodeEditorDemos.cs:223-278 — no float, no SurfaceOverlay, no
motion). Completion popups are PAINTED surfaces (and C-5 flags their chrome as off-recipe — do not
copy it); ClampPopup (:660-669) shows the _contentRect positioning pattern. Flat TextBox
(TextBox.cs:306) + AdornedInput/InputGroup are the composite recipe precedents. No toggle-icon-button
control exists in the framework.

## Mechanism decisions

1. **Real hosted controls, not a painted simulation**: `internal FindReplaceBar : Panel` added as a
   REAL child of CodeDisplay in the control tree (the inputs must be actual TextBoxes — typing, IME,
   focus; painting a fake input would rebuild TextBox). CodeDisplay arranges it itself: pinned
   top-right inside the content rect, SpacingSm inset, above the text (z: painted after content;
   hit-test naturally prefers the deeper child). Hidden by default (Visible=false); it never affects
   the editor's own measure/scroll metrics.

2. **Chrome per the contract**: SurfaceOverlay fill, 1px Border, RadiusMd, Raise 2 shadow, SpacingSm
   padding. Find row (CellSm): Flat find TextBox (min 200px) → match counter (Small, ForegroundMuted;
   "3 of 14", zero matches = "No results" — the input NEVER turns destructive) → three 24px toggles
   (match case / whole word / regex; checked = Primary@14% fill + Primary icon; tooltips "Match case"
   / "Whole word" / "Use regular expression") → prev / next / close 24px icon buttons. A leading
   chevron (24px) expands the replace row beneath: Flat replace TextBox + Replace + Replace All small
   buttons. Toggle buttons are a minimal private control inside the bar module (checked state +
   recipe; NOT public API — a public ToggleIconButton is a Phase-8 note if a second consumer appears).

3. **Wiring — the bar drives the EXISTING engine, no second engine**: find-text changes re-run
   `Find(query, case, word, regex)` live per keystroke (the engine already recomputes cheaply);
   toggle flips re-run with the new flags; prev/next → FindPrevious/FindNext; Enter in the find input
   = FindNext, Shift+Enter = FindPrevious; F3/Shift+F3 work while focus is INSIDE the bar (bar-level
   key handling forwards to the engine — editor-level F3 already works). Counter renders from
   MatchCount/CurrentMatchIndex.

4. **Open paths**: Ctrl+F shows the bar (find row) and focuses the find input; Ctrl+H shows it with
   the replace row expanded (existing readonly gate unchanged: readonly Ctrl+H stays a no-op —
   ledger note for a find-only fallback). Public API: `ShowFindBar()`, `ShowReplaceBar()`,
   `HideFindBar()`, `IsFindBarVisible`, and `public bool UseBuiltInFindBar` (default true).
   FindRequested/ReplaceRequested/GoToLineRequested KEEP FIRING in all cases (back-compat for hosts);
   `UseBuiltInFindBar=false` restores exactly today's events-only behavior. Ctrl+G/go-to-line stays
   event-only (out of scope).

5. **Esc + close semantics (the 4.3 layering)**: Esc with focus in the bar → hide the bar, return
   focus to the editor text, and ClearSearch (highlights die with the bar — matches the existing
   editor-Esc contract). The close X does the same. Editor-internal Esc consumers stay innermost
   (signature help, multi-caret collapse fire first when the EDITOR is focused — unchanged order,
   Input.cs:711-719, with bar-hide taking the ClearSearch branch's place when the bar is visible).

6. **Motion**: slide from the top edge — enter 180ms (Tokens.MotionOpenMs, Easing.Entrance), exit
   ~110ms (MotionOpenMs × MotionExitFactor, Easing.Exit); reduced motion snaps (free via clamped
   tokens). The slide is a bar-local offset during arrange/paint (the established in-tree
   IVisualEffect/IFrameTickable overlay pattern) — the editor content never moves.

7. **Demo**: the hand-assembled external row (CodeEditorDemos.cs:223-278) is REPLACED by the built-in
   bar (a button/notes invoking Ctrl+F/Ctrl+H + ShowFindBar), plus a `UseBuiltInFindBar=false`
   host-owned example retained in miniature to document the opt-out.

## Out of scope (ledgered)

Pre-filling the find input from the current selection; persistent last-query F3 re-find after close;
go-to-line UI (Ctrl+G); C-5 completion-popup chrome conformance; readonly find-only Ctrl+H fallback;
public toggle-icon-button control.

## Tests (acceptance) — HWND-free via seams; bar is greenfield

(a) Ctrl+F shows the bar + focuses the find input + FindRequested still fires; UseBuiltInFindBar=false
→ events only, bar never shows. (b) Chrome ops: SurfaceOverlay/1px Border/RadiusMd/shadow, top-right
SpacingSm inset, CellSm row. (c) Typing live-drives Find; each toggle re-runs with its flag; checked
toggle recipe ops (Primary@14% + Primary icon). (d) Counter: "3 of 14" tracking CurrentMatchIndex;
zero matches renders "No results" Muted and the input paints NO destructive border. (e) prev/next +
Enter/Shift+Enter step matches; F3/Shift+F3 from inside the bar step. (f) Ctrl+H expands the replace
row; Replace/ReplaceAll call the engine (counts asserted); readonly keeps Ctrl+H inert. (g) Esc from
the bar hides it, focus returns to the editor, search cleared; editor-innermost Esc order regression
(signature-help/multi-caret first). (h) Slide motion pinned to the tokens; reduced-motion snaps.
(i) Existing CodeDisplaySearchTests + FindMatchRenderingTests untouched; editor measure/scroll metrics
unchanged with the bar visible. Demo rebuilt per decision 7.
