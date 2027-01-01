# Hinting of glyphs

**Asked:** the part of R36 that was left: TrueType glyphs fitted to the pixels by the font's own programs. The owner on 2026-12-31: "add them in, we will use it soon".

**Branch:** `feat/imaging-glyph-hinting`, cut from local `master` at `d07101cd8c`. Pushed with `master` on 2026-12-31.

## Decisions

- D1: ported from FreeType 2.15.0 itself, not from `skrifa` as the programme plan had it. FreeType is what the points are compared with, its licence allows it, and the canvas already ports its rasterizer.
- D2: the rules of FreeType's interpreter 40, as for smooth text: glyphs move up and down only and keep their widths. A font that asks to be moved across is, and so is one of the older fonts whose glyphs fall apart otherwise.
- D3: off by default. `FontInstance.Hint(size)` gives a `HintedFont` with outlines in pixels; `GlyphStyle.Hint` draws text so. Text that is turned, slanted, emboldened or unevenly scaled is drawn unhinted.
- D4: the storage, control values and twilight points of the size are given back before each glyph. FreeType lets one glyph's twilight points reach the next, so a glyph there can depend on what was loaded before it.
- D5: a program that never ends stops where FreeType stops it, and its steps count as glyph work, so that `FontLimits` holds.

- D6: a font that asks for whole sizes (bit 3 of `head`'s flags, common among hinted fonts) is hinted for the nearest one, as FreeType does. The painter then keeps the glyphs as wide as the size asked for, so that they fit their advances, and draws unhinted when the two sizes are more than a 16th apart.
- D7: the painter draws a glyph unhinted when its program is damaged or passes the font's limit; `HintedFont` itself refuses it.

## Left out

PostScript hints (CFF and Type 1), hinting of fonts without programs, and the older interpreter 35 for black and white text. No host uses the option yet: SVG, PDF, books and the text layout draw unhinted as before.

## Checks

All on Linux x64. CI is green on Linux and Windows since `dd3ab9b332`; macOS and Arm wait for the nightly run.

| Check | Result |
|---|---|
| Points of 105,682 glyphs in 27 installed and the committed fonts, 7 sizes | FreeType's, but for 3 of a variable font away from its default, each by a 64th of a pixel: FreeType adds variations up in 65,536ths |
| 47,000 glyphs of fonts changed to move across, to stay at the defaults, or with varied control values | FreeType's |
| 46,608 glyphs with random programs | FreeType's |
| Committed reference: 27 runs, 3,638 glyphs (`graphics/hinting`, `tools/graphics/hinting_reference.py`) | exact, but for one number in each of two runs of the variable font |
| Text of 11, 13 and 16 pixels, plain and hinted, looked at | bars and x-heights are sharp; the spacing is the same |
| 890,000 fonts with damaged programs, tables and glyphs (25 million glyphs) | only the documented refusals; the slowest glyph took 17 ms, the most memory for a size was 3.8 MB |
| Review by a second reader | eight findings, all taken: loops over empty contours and over the regions of `HVAR` that were not counted as work, memory for each size, the scale of fonts with whole sizes, text that became undrawable, a value left over from the glyph before, baselines at half pixels, documentation |
| Strict builds | .NET 10 and .NET 11: clean |
| Tests | fonts, graphics, architecture and fuzz replays (54,133), shaping, PDF and SVG (3,795), documents, pages and layout (4,958), tools (2,082): none failed |
| Campaigns of an hour: `font-sfnt`, `font-woff2`, `font-charstrings`, `font-subset`, `graphics-glyphs`, `text-shaping`, `text-paragraph` | clean at `e7b9cf4b64` |
| Campaign of `graphics-canvas` | found an older fault: under a scale of about 1e86 a band of a picture left out dashes that the whole one drew. Fixed; the input is a test, and the hour after it was clean at `d05bb322a9` |
