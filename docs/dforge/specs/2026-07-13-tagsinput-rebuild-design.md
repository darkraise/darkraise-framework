# TagsInput rebuild — design (Phase 7.4, finding TI-3, §M #11)

Status: accepted 2026-07-13 (controller design off the 7.4 recon). Normative acceptance contract:
docs/win32ui/design/text-input.md §TagsInput (text-input.md:416-479) + the category header rules
(:1-12) + controls-catalog.md row 30. This doc records mechanism decisions; the contract governs
recipes/values. DEPENDS ON 7.3's generalized `TextBox.KeyInterceptor` EDIT-seam hook (see the amended
7.3 spec decision 2) — 7.3 lands first.

## What exists (recon-verified)

A 63-line stub: bordered Panel (ShowBorder/CornerRadius — not the token well recipe) + horizontal
StackLayout (cannot wrap) + a NON-Flat bordered inner TextBox (the §M #11 double border) + display-only
Badge pills (no X, no removal — no RemoveTag exists) + comma-commit only when text ENDS with a comma
(Enter is a no-op by admission; the XML doc's Backspace claim is a lie). Zero tests. Public surface to
keep source-compatible: `Tags` (IReadOnlyList<string>), `TagsChanged`, `AddTag(string)`,
`View.TagsInput()`. FlowLayout is a drop-in ILayoutManager (6.1-guarded) with no production consumer
yet; MultiSelect's paint-rect chips are a pattern reference but wrong recipe (Surface3 rest, hand
literals) and not a real control; AdornedInput/InputGroup are the wrapper-owns-border focus-within
composites to copy; Textarea.MaybeAutoGrow is the row-delta RequestHostLayout guard; CodeClipboard
(internal, same assembly) is the only clipboard reader; Ctrl+V reaches the EDIT natively today —
EditSubclassProc is the pre-insertion interception seam.

## Mechanism decisions

1. **`TagChip` — a new INTERNAL child control** (real control participating in layout, replacing Badge
   pills; not public API — MultiSelect chip migration is a Phase-8 note). Recipe per the contract's chip
   table: height CellSm, RadiusSm, Surface2 rest / Surface3 hover (90/140 via the 5.1 tempo — box-model
   fills), X-pressed Surface3 instant; label Small 12px Foreground, SpacingSm horizontal padding, 16px X
   glyph ForegroundMuted→Foreground on hover, SpacingXs gap after label; keyboard-selected =
   SelectionFill + 1px BorderFocus outline; invalid = Destructive@14% fill + Destructive 1px border +
   16px circle-alert replacing the leading padding; disabled = 45% and the X disappears. Label capped
   ~24ch with END ellipsis via the 6.4 trim seam (measure with the same API — the DWrite rule). X
   hit-zone = right-region rect in the chip's own OnMouseUp (the chip IS a control; no parent-side
   rect lists). Chip create = Pop (fade + 0.98→1 scale, `Tokens.MotionStateMs` 150 via
   Easing.Entrance); removal = 90ms fade-out (×MotionExitFactor, Easing.Exit) then instant reflow —
   durations from motion tokens so reduced-motion snapping comes free; NEIGHBORS NEVER TWEEN position
   (text-driven geometry rule).

2. **The well becomes the standard composite** (AdornedInput/InputGroup pattern): UsesBoxModel +
   ComputeBoxStyle — SurfaceSunken, border priority error > focus-within > hover > rest, RadiusMd, 1px,
   focus ring while focus-within (destructive ring while HasError), ClipChildren. The Panel
   ShowBorder/CornerRadius border dies. Layout = FlowLayout(SpacingXs, SpacingXs); box padding
   SpacingXs vertical / SpacingSm horizontal. Ghost input = the existing TextBox with **Flat = true**
   (kills §M #11), min-width ~8ch, placeholder only when the set is empty, ALWAYS the last child (the
   existing Remove/Add reorder trick on every chip insertion). Click on empty well space focuses the
   ghost (InputGroup OnMouseDown shape — skip when the hit lands on a chip).

3. **Focus-within** = ghost input focused OR a chip keyboard-selected. Chip selection is a
   TagsInput-managed index (chips are NOT focusable; the EDIT keeps OS focus — selection is rendered
   state, cleared on ghost blur).

4. **Commit paths**:
   - Enter: wire the ghost's existing `Submitted` (replacing the "no-op" admission) → commit trimmed
     text if non-empty.
   - Typed comma: TextChanged splits on ALL commas — every completed segment commits (trimmed,
     non-empty), the remainder after the last comma stays as ghost text. (Fixes the ends-with-comma
     bug and mid-string commas.)
   - Paste: intercept BEFORE insertion at the EDIT seam — EditSubclassProc gains a WM_PASTE + Ctrl+V
     branch gated on a new nullable `internal Func<string, bool>? PasteInterceptor` (null = native
     paste, zero behavior change elsewhere); TagsInput's interceptor reads the clipboard
     (CodeClipboard.GetText — same assembly; extraction to a shared helper is a Phase-8 note), and if
     the text contains a comma: splits, commits ALL segments including the last (the contract:
     "pasting 'a, b, c' … creates three chips"), swallows the paste. Comma-less paste returns false
     (native insertion).
   - Duplicates: rejected silently + a 150ms BorderHover pulse on the EXISTING chip (a one-shot
     outline flash on the chip, `MotionStateMs` tempo). No error UI for dupes.

5. **Validation / invalid chips**: `public Func<string, bool>? TagValidator` (null = everything valid).
   A committed value failing validation is KEPT VISIBLE as an invalid chip (never dropped) and excluded
   from `Tags`; `HasError` (public, also externally settable) reports true while any invalid chip
   exists → box border/ring go Destructive. Removing the invalid chip clears the derived error.

6. **Keyboard** (via the 7.3 `KeyInterceptor` allowlist — TagsInput consumes conditionally, returning
   false whenever the EDIT should keep native behavior): Backspace on EMPTY ghost → select last chip;
   second Backspace deletes it. Left at caret 0 (or from a selected chip) moves selection left; Right
   moves right and past the last chip returns to the ghost. Delete removes the selected chip. Deletion
   moves selection to the nearest neighbor (focus never lost, §10); deleting the only chip returns to
   the ghost. Any typing clears chip selection back to the ghost.

7. **Wrap-and-grow**: MeasureOverride derives height from FlowLayout's wrapped rows (min height Cell;
   grows by whole chip rows); the Textarea MaybeAutoGrow guard — cache arranged row count,
   RequestHostLayout ONLY on delta (typing-cadence instant, never animated). FlowLayout's unbounded
   caveat noted: the well wraps against its bounded width (standard for wells in Field/forms).

8. **Single-row variant**: `public bool SingleRow` (default false) — fixed Cell height, no wrap
   (FlowLayout swapped for the horizontal flow at one row), content auto-scrolls horizontally so the
   ghost input stays visible while chips overflow-clip to the left. Full interactive horizontal
   scrolling (wheel/drag) is DEFERRED (ledger note) — auto-scroll-to-editor is the shipped slice.

## Out of scope

Public Chip control / MultiSelect chip migration (Phase 8 note); shared Clipboard helper extraction
(Phase 8 note); interactive single-row scrolling beyond auto-scroll; dropdown suggestions (the contract
bans bolting a dropdown on); tag reordering/drag; size ramp.

## Tests (acceptance) — HWND-free via handler/hook/seam calls; greenfield (no existing tests)

(a) Commit matrix: Enter commits trimmed non-empty; typed "a,b" commits a with "b" remaining; "a,,b,"
commits a and b once each; whitespace-only segments dropped. (b) Paste interceptor: "a, b, c" → three
chips + swallowed + ghost empty; comma-less paste returns false (native); interceptor null for plain
TextBox. (c) Duplicate: silent reject + pulse state visible on the existing chip; Tags unchanged.
(d) Validator: failing value → invalid chip rendered (Destructive recipe ops), excluded from Tags,
HasError true, box border Destructive; removal clears. (e) Keyboard matrix per decision 6 incl.
selection-moves-to-neighbor and typing-clears-selection; EDIT-native behavior preserved when the hook
returns false (caret-mid-text Backspace). (f) Chip recipe render ops: rest/hover/selected/invalid
fills+outline, X zone hit removal, label ellipsis cap. (g) Wrap: N chips in a bounded width → row
count grows, height grows by whole rows, RequestHostLayout fires only on row delta. (h) SingleRow:
height fixed at Cell, ghost visible after many chips. (i) Motion: chip enter at 150/Pop, removal 90;
reduced-motion snaps (seam). (j) Source-compat: Tags/TagsChanged/AddTag/View.TagsInput() unchanged;
RemoveTag added. (k) Flat ghost: exactly ONE border painted (the §M #11 regression pin). Demo:
replace the static sections with live add/remove/keyboard/paste/invalid/single-row examples.
