# SVG renderer

**Asked:** R41 of the media programme (wave D): SVG drawn without an operating system, in asset previews and web pages too, and the SVG glyphs of OpenType fonts.

**Branch:** `feat/imaging-svg`, on `feat/imaging-text-backend`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: `Graphics/Svg` follows resvg and usvg 0.45.1. Filters, style sheets and parts of the text layout are ported; the scene and the drawing are written on the framework's canvas.
- D2: where resvg departs from the standard and Chrome does not, the framework does as Chrome (filters in turned spaces, some text placement, references in a circle).
- D3: a document reads nothing outside itself. Only `data:` pictures are drawn.
- D4: all of resvg's test documents are committed in one 11 MB archive, not a part of them as planned: drawing them takes seconds.
- D5: `SvgRasterizer.Default` is what `Assets` and `Web` use when a host names none. The Win32UI `WebView` keeps Direct2D (programme rule) and falls back to it, so text in SVG pictures is still not shown there.
- D6: the plan asked for one path-data reader shared with `Web`. `Web` has none, so there was nothing to join.
- D7: every loop and recursion is charged to one budget (`SvgWork`), because small documents can ask for unbounded work.

## Checks

| Check | Result (2026-12-27, Linux x64) |
|---|---|
| resvg's 1,695 documents | none fails; 250 differ by more than 0.2 % of pixels, each with an approved picture and a reason |
| 1,998 SVG files of the local project folders (gate 17) | all drawn |
| hostile documents | refused within the budget on a 1 MB stack |
| Windows, macOS, Arm, NativeAOT | not run yet; the single CI run at the end |

## Log

- 2026-12-27: `ci.yml` had passed no seeds to seven fuzz targets, so their campaigns had found almost nothing; fixed for every target with a `seeds` folder.
- 2026-12-27: automated reviews of the commits found work and memory that the limits did not count (shared filters that draw each other, style rules, merges of many layers, pictures held by filters) and a division by zero for a filter out of sight. All fixed, with a test for each; the same search found three more: inherited long values, gradients of many stops, and selectors of many parts, which overflowed the stack.
- 2026-12-27: the first seeded fuzz run found a pattern's tile larger than the limits allow; fixed.
