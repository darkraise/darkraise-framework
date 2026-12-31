# Vector canvas

**Asked:** the vector canvas of the media programme (R40; wave C's last epic, wave D step 1): paths, fills, strokes, gradients, patterns, clips, groups, blend modes, anti-aliasing and path boolean operations, drawn into a pixel buffer
**Panel:** -
**Approved:** the programme plan names the scope, the origins and the oracles; the owner has not read this plan
**Branch:** `feat/imaging-canvas`, stacked on `feat/imaging-codec-hardening` (`f4c2f14af`), which waits for its one CI run
**Closed:** -

## Decisions

- **D1 Folder.** `src/Darkraise/Graphics`, namespace `Darkraise.Graphics`, internals in `Rasterization`, `Stroking`, `Compositing` and `PathOperations`. It names only the BCL, `Darkraise.IO`, `Imaging.Pixels`, `Imaging.Primitives` and the file-format failures; a layering test holds it. Glyphs reach it as paths: the adapter over `IGlyphOutlineSink` belongs to the glyph epic.
- **D2 Coverage is FreeType's.** Edges are 24.8 fixed point, cells hold cover and area, and a pixel's coverage is one of 0 to 255, equal to `ftgrays` 2.15.0 bit for bit on every scene. Its band recursion is replaced by a sort of the cells of one row range, which gives the same sums.
- **D3 Colours are premultiplied `Vector4`.** `Paint.Fill(int x, int y, Span<Vector4> pixels)` is the one method a paint overrides, so a host can add its own. The target is `Gray8`, `Rgba8`, `Bgra8`, `Rgba16`, `Bgra16` or `RgbaFloat`; a span is read, blended and written back in that format.
- **D4 Groups are float layers** of the size of the clip's bounds. A knockout group keeps its shape beside its colour (PDF 1.7, 11.4). A mask is a coverage plane made from a layer's alpha or luminosity, through an optional 256-entry transfer table.
- **D5 Clips** are a rectangle plus one coverage plane; a second path clip multiplies into it. A clip that is a pixel-aligned rectangle never allocates the plane.
- **D6 Strokes are outlines.** The stroker (tiny-skia-path 0.12.0, in double) turns a stroke into a path that the filler draws non-zero. A width of zero is a hairline: one device pixel wide whatever the matrix.
- **D7 Limits.** `GraphicsLimits`: points of a path after flattening and dashing, cells of one fill, bytes of layers and masks alive, nesting of groups. A call past one throws `ImageLimitExceededException`. Coordinates outside the 24.8 range are clipped before they are converted, and a value that is not finite makes the segment empty.
- **D8 Bands.** `Canvas` takes the target's origin in the picture, so a caller renders any row range into a small buffer; bands put together equal the whole picture byte for byte.
- **D9 Ported files** carry the header and the attestation the other ports carry; notices for tiny-skia (BSD-3-Clause), path-bool (MIT) and FreeType (FTL) go into `THIRD-PARTY-NOTICES.md`.

## Parts, each committed when its checks pass

| Part | What | Oracle | Lines |
|---|---|---|---|
| A | `GraphicsPath`, `PathBuilder`, flattening, bounds, transform, arcs | own maths, tiny-skia's cases | 900 |
| B | the coverage rasterizer, non-zero and even-odd | `ftgrays.c` built standalone, exact | 900 |
| C | stroker (joins, caps, miter limit), dashes, hairlines | skia-python 144.1 within a tolerance | 2,000 |
| D | solid, linear, radial, conic, mesh (free-form, lattice, Coons, tensor), image and tiling paints | skia-python; PDFium for meshes | 2,200 |
| E | `Canvas`: fill, stroke, draw image, clips, layers, knockout, 16 blend modes, masks, bands | skia-python; PDF 1.7 formulas for knockout | 1,900 |
| F | union, intersection, difference, exclusion, division | path-bool 1.0.5's fixtures; coverage of the result against the combined coverages | 1,600 |
| G | about 150 scenes, their generator and conformance rows | the oracles above | 700 |
| H | fuzz target, NativeAOT checks, bench rows, README, changelog, `CLAUDE.md` | - | 700 |

Order: A, B, then C and E's plain fill, then D, the rest of E, F, G, H. The oracles of A and B need only a C compiler.

## Checks

- Focused tests while building; at the end the local push set and sweep, one hour of the new fuzz target, strict .NET 11 builds. No push (owner, 2026-12-26).
- `Imaging/Vector`, `Selections`, `Compositing` and `Models/Rendering` stay as they are: joining their private rasterizers would move golden images.

## Log

- 2026-12-26: plan written. Sources in the scratch folder's `ref/canvas`, SHA-256: freetype-2.15.0 `9186627467a6…`, tiny-skia 0.12.0 `47ffee5eaaf5…`, tiny-skia-path 0.12.0 `edca365c3fac…`; path-bool 1.0.5 comes from npm, compiled JavaScript only.
- 2026-12-26: A to H built, except the benchmark rows. What differs from the plan:
  - Boolean operations use an algorithm of our own, not a port: path-bool ships compiled JavaScript only.
  - Tiling is `ImagePaint` with `TileMode.Repeat`. Meshes are checked by their own mathematics instead of PDFium.
  - The 230 reference scenes run as tests on every push, so there are no separate conformance rows.
  - No benchmark rows: the harness compares with native C references and has none for a canvas. Best of 25 on the dev host,
    1024 × 1024 Rgba8, under the JIT, against Skia 144's CPU rasterizer (multiplied target, called from Python):

| Work | Canvas | Skia |
|---|---|---|
| ellipse of 1000 px, opaque | 0.27 ms | 0.14 ms |
| the same, half clear | 3.7 ms | 1.9 ms |
| the same, multiply | 12.7 ms | 1.0 ms |
| linear gradient over everything | 8.7 ms | 10.8 ms |
| 2,000 ellipses of 20 px | 8.0 ms | 6.2 ms |
| stroke of 100 cubics | 4.5 ms | 3.5 ms |
| the same, dashed | 4.9 ms | 8.9 ms |
| group at half opacity | 5.3 ms | 0.5 ms |

  Blends other than normal and groups are the slow parts: both work pixel by pixel in floats.
