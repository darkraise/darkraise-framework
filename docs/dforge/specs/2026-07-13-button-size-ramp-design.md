# Button size ramp — design (Phase 7.2, finding A-7)

Status: accepted 2026-07-13 (controller design off the 7.1/7.2 recon). Normative acceptance contract:
docs/win32ui/design/actions.md §Button "Variants & sizes" table (actions.md:46-52) + anatomy min-width
rule (actions.md:21-24). This doc records mechanism decisions; the table governs values.

## What exists (recon-verified)

Button is single-size: MeasureOverride (Button.cs:241-258) reads Tokens.ControlHeight (=Cell 32),
Tokens.ButtonPaddingX (12), Tokens.FontSizeMd (13) — hug-honest post-Phase-6 shape (explicit-size
early-return + icon-only-square special case) that must be PRESERVED. No min-width clamp. Tokens
ButtonPaddingXSm/XLg exist unconsumed. CellSm/Cell/CellLg = 24/32/40 (already spec-exact after 1.6).
FontSizeEmphasis (14) exists on the §4 ramp. Four BasicControlsTests pin height == ControlHeight with no
size set. ButtonBuilder has no size API; the Size(enum) chain-method precedent is
ThemeSettingsBuilder/CircularProgressBarBuilder.

## Mechanism decisions

1. **`public enum ButtonSize { Sm, Md, Lg }`** (top-level in Controls, ThemeSettingsSize precedent) +
   `public ButtonSize Size` on Button, DEFAULT **Md** ≡ today's exact behavior (the four existing height
   pins survive unchanged). Guarded setter → `RequestHostLayout()` + `Invalidate()`.

2. **Per-size resolution, read live at measure AND paint from the SAME source** (the DWrite
   measure-vs-paint weight/size agreement rule — one private lookup, both callers):
   | Size | Height | PadX | Label |
   |---|---|---|---|
   | Sm | `Tokens.CellSm` (24) | `Tokens.ButtonPaddingXSm` (8) | `Tokens.FontSizeSmall` (12) / 600 |
   | Md | `Tokens.Cell` (32) | `Tokens.ButtonPaddingX` (12) | `Tokens.FontSizeBody` (13) / 600 |
   | Lg | `Tokens.CellLg` (40) | `Tokens.ButtonPaddingXLg` (→16, see 3) | `Tokens.FontSizeEmphasis` (14) / 600 |
   Weight stays FontWeightBold (600) at every size. Icon stays 16px at every size (spec §8 note);
   IconTextGap stays SpacingSm. Icon-only buttons stay square at the SIZE height.

3. **Token correction (the open A-9 slice)**: `ButtonPaddingXLg` 20 → 16 (= SpacingLg) in
   DensityMetrics.Comfortable (density scaling recomputes the rest). Recon: NOTHING consumes
   ButtonPaddingXLg today, so the change is behavior-inert until Lg buttons exist. ButtonPaddingY* are
   untouched (the spec table defines horizontal padding only; height is token-fixed).

4. **Min text width**: after content measurement, text buttons (Text non-empty) clamp
   `w = max(w, 2 × Tokens.Cell)` — the anatomy's literal "2 × Cell (64px)", applied at ALL sizes
   (the rule is anchored to the md Cell token, not per-size). Icon-only buttons are exempt (square).
   Explicit `Width` still wins over everything (§13.1 priority — the existing early-return).

5. **Builder**: `ButtonBuilder.Size(ButtonSize s)` as the fifth chain method.

6. **ButtonGroup coupling (7.1)**: mixed sizes in a group are a Do/Don't usage error — no enforcement
   (same call as 7.1 decision 6). The demo's group examples stay single-size.

7. **Demo**: ButtonsDemos gains a "Sizes" section — Sm/Md/Lg rows (Primary + Secondary), icon-only at
   each size, and one short-label button demonstrating the 64px min-width clamp.

## Out of scope

FontWeightDisplay/other steps; ButtonPaddingY changes; per-size icon scaling (spec pins 16px); Toggle /
IconButton-family ramps (Buttons only — other controls keep ControlHeight); CheckBox/RadioButton
builder Size(int) naming inconsistency (noted for Phase 8).

## Tests (acceptance)

(a) Per-size measure: height 24/32/40, a fixed text's width shifts with the per-size padding + font
step (compute expectations via Renderer.MeasureText at the same size/weight). (b) Min-width: a "Go"
text button measures ≥ 2×Cell at every size; icon-only exempt (square at size height). (c) Paint: the
label text op records the per-size font size (RecordingDrawingContext), same value measurement used.
(d) Default regression: the four existing BasicControlsTests pins pass UNTOUCHED (default Md ≡ today).
(e) Explicit Width/Height still win. (f) Builder chain sets Size. (g) ButtonPaddingXLg == SpacingLg
pinned in DensityTests (Comfortable = 16). (h) Setter guarded (no-op same value) + requests layout.
