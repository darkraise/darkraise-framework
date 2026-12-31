# Glyph rasterization

**Asked:** glyph rasterization of the media programme (R36; wave D): anti-aliased glyphs at any place between pixels, colour
fonts, bitmap strikes, synthetic bold and slant, and TrueType hinting as an option, drawn on the vector canvas.

**Branch:** `feat/imaging-glyphs`, on `feat/imaging-canvas`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: `Darkraise.Graphics.Text` draws; it names the canvas, `Text.Fonts` and `Text.Shaping`. The canvas and the fonts do not know it.
- D2: unhinted outlines at their exact place are the default. There is no cache of drawn glyphs, only of outlines: a small glyph takes about 4 µs to fill, and exact places would make a cache of pixels miss.
- D3: the painter comes first and hinting last, against the programme plan's order, because the text backend, SVG and PDF wait for the painter and none of them needs hinting.
- D4: a bold glyph is the union of its outline and a pen along it, so that its counters shrink and overlaps stay filled.

- D5: hinting (part E) is put off to the end of wave D. Nothing in the wave draws hinted text, and the interpreter is as large as all the other parts together. It is built when a consumer asks for it or the wave is done.

## Parts

| Part | What | Oracle |
|---|---|---|
| A | `GlyphPainter`, `PlacedGlyph`, `GlyphStyle` | FreeType 2.15.0, unhinted |
| B | `COLR` version 0 and `CPAL` | Skia |
| C | `COLR` version 1: paint graph, gradients, transforms, composite modes, variations | Skia |
| D | bitmap strikes: `CBDT`/`CBLC`, `EBDT`/`EBLC`, `sbix` | FreeType |
| E | TrueType hinting with `cvar`, FreeType's version 40 rules | FreeType, exact in 26.6 |
| F | fuzz target, native checks, README, changelog | - |

SVG glyphs belong to the SVG epic. PostScript hinting is out.

## Log

- 2026-12-26: A built. FreeType cuts unhinted PostScript points to whole font units and flattens cubics coarsely, so the comparison allows a few pixels to differ by up to 40 levels.
- 2026-12-26: B and C built. FreeType, and so Skia, misreads the 32-bit deltas of a variable `COLR` transform; fontTools gives our values.
- 2026-12-27: D built; all 66 bitmaps equal FreeType's at their own size. FreeType takes the offset to the right of a part of a compound bitmap for bits, which is wrong in grey strikes; ours are pixels, as the format says. JPEG and TIFF pictures in `sbix` and its `flip` records are left out: the outline shows. F built as `graphics-glyphs`.
