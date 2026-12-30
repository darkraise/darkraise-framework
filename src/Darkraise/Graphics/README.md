# Darkraise.Graphics

A portable vector canvas: it fills and strokes paths and draws pictures on a `PixelBuffer`, on any system, with no
dependency. Every pixel an edge crosses is covered by the exact share of its area.

```csharp
using PixelBuffer target = PixelBuffer.Allocate(400, 300, PixelFormat.Rgba8);
var canvas = new Canvas(target);
var green = new ColorRgba(0, 160, 60, 255);
var yellow = new ColorRgba(255, 220, 0, 255);

GraphicsPath leaf = new PathBuilder().MoveTo(50, 250).CubicTo(50, 50, 350, 50, 350, 250).Close().ToPath();
canvas.Fill(leaf, new LinearGradientPaint(new(50, 50), new(350, 250), [new(0, green), new(1, yellow)]));
canvas.Stroke(leaf, new Stroke(4) { Join = LineJoin.Round, Dashes = [12, 6] }, new SolidPaint(new ColorRgba(0, 60, 0, 255)));

canvas.Opacity = 0.5;
canvas.Blend = PaintBlend.Multiply;
canvas.BeginGroup();
// ... everything drawn here is put on the canvas as one object ...
canvas.EndGroup();
```

## Parts

| Type | What it is |
|---|---|
| `PathBuilder`, `GraphicsPath` | lines, quadratic and cubic curves, arcs, rectangles, ellipses; immutable once built |
| `GraphicsPath.Combine` | union, intersection, difference and exclusion of two shapes; curves stay curves |
| `Stroke` | a pen: width, caps, joins, miter limit, dashes; a width of 0 is one pixel at every scale; `GetOutline` gives its outline |
| `SolidPaint`, `LinearGradientPaint`, `RadialGradientPaint`, `ConicGradientPaint`, `ImagePaint`, `MeshPaint` | what a shape is painted with; `Paint.WithMatrix` moves one, and a class derived from `Paint` adds another |
| `Canvas` | the drawing: matrix, clips, opacity, blends, groups, masks |
| `GraphicsLimits` | what a drawing may cost |

## Text

`Darkraise.Graphics.Text` draws a font's glyphs on a canvas.

```csharp
FontFace face = FontFile.Load(File.ReadAllBytes("NotoSans-Regular.ttf")).Faces[0];
GlyphRun run = TextShaper.Shape(ShapingFont.Create(face.DefaultInstance), "Hello", 0, 5, new ShapingOptions());
var painter = new GlyphPainter(face.DefaultInstance);
PointD end = painter.Draw(canvas, run, new PointD(20, 60), 32, new SolidPaint(new ColorRgba(0, 0, 0, 255)));
```

- A `GlyphPainter` keeps the outlines it has read; make one for each font and style and use it for all text in it.
- Glyphs lie exactly where they are placed, between pixels too, so text keeps its spacing at every size.
- `new GlyphStyle { Hint = true }` fits outlines to the pixels with a TrueType font's own programs, which makes small text crisper.
  It serves upright text on an evenly scaled canvas: baselines go to whole pixels, and advances stay. Other text is drawn unhinted.
- `GlyphStyle` makes a bold or slanted face of a font that has none, and picks a colour font's palette.
- Colour glyphs (`COLR` versions 0 and 1, with their variations) take their own colours; the paint is used where the font asks
  for the text's. Its alpha therefore does not fade them: `Canvas.Opacity` does. They agree with Skia on
  `graphics/color-glyphs`.
- Pictures (`sbix`, `CBDT`) are drawn before an outline, and one-colour bitmaps (`EBDT`) only in a font without outlines. The
  smallest strike that need not be enlarged is resized to the text. PNG is the only packed kind read, up to 1,048,576 pixels;
  a glyph stored as JPEG or TIFF shows its outline. At their own size they agree with FreeType on `graphics/bitmap-glyphs`.
- FreeType's coverage adds up signed areas, so two outlines that wind opposite ways cancel in a pixel they share.
- A paint's coordinates are the canvas's, so a gradient runs over the text and not over each letter.
- The coverage is FreeType 2.15.0's within the rounding of its points (`graphics/glyphs`, `tools/graphics/glyph_reference.py`).

## SVG

`Darkraise.Graphics.Svg.SvgRasterizer` draws SVG files on any system: the shapes, text, gradients, patterns, markers, clips,
masks and filters of SVG 1.1, with the parts of SVG 2 that resvg 0.45.1 draws. It is an `ISvgRasterizer`
(`Darkraise.Imaging.Svg`), and what the asset previews and web pages use where the host names no other.

```csharp
byte[] file = File.ReadAllBytes("icon.svg");
SvgDocumentInfo info = SvgDocument.Read(file);
using PixelBuffer icon = SvgRasterizer.Default.Rasterize(file, info, SvgRasterRequest.Whole(info, 256));
```

- `SvgOptions` names the fonts (the system's unless set), the family of a text that names none, the codecs of the pictures in a
  document, the languages `systemLanguage` is compared with, and the limits.
- A document reaches nothing outside itself: a picture is drawn only from a `data:` address, and a link to another file or
  to the network counts as missing. Scripts, animations and `foreignObject` are not run or drawn.
- `SvgLimits` bounds the elements with their copies, the pixels of pictures and filters, and the steps of the whole drawing;
  past one, or nested too deep for the thread's stack, a document is refused with `ImageLimitExceededException`.
- The `SVG ` glyphs of an OpenType font are drawn in a document's text. `GlyphPainter` does not draw them.
- Not supported: documents in a one-byte encoding .NET has no table for, such as Windows-1251; `direction="rtl"` as the
  direction of a whole text (right-to-left words are set right).
- All 1,695 pictures of resvg's tests are drawn in the tests; `conformance/README.md` (SVG) says where they differ.
- A rasterizer never changes and may be used by many threads at once; it keeps the fonts it has read.

## Rules

- **Coordinates.** One unit is one pixel, y goes down, and a pixel's centre is at a half. `Canvas.Matrix` moves the points of
  a drawing into the picture, and a paint's coordinates move with it.
- **Colours** are mixed as they are stored. The canvas applies no colour profile and no gamma; convert a picture first
  (`Darkraise.Imaging.Color`) when its profile matters. A gradient mixes its colours before they are multiplied by their
  alpha.
- **Targets** are interleaved gray and RGB of 8 or 16 bits or floats, with or without alpha, straight or multiplied. 8-bit
  RGBA and BGRA are the fastest.
- **Groups** follow PDF 1.7 (11.4): isolated or not, knockout or not. A clip, mask, opacity and blend set before
  `BeginGroup` apply once, to the group as a whole.
- **Masks** come from a group: `EndMask` makes one of its alpha or its luminosity, and `Canvas.Mask` applies it.
- **Bands.** `new Canvas(band, new PointI(0, firstRow))` draws the same steps into a buffer that holds some rows of the
  picture. Bands put together equal the picture drawn whole, byte for byte, so a large page needs one small buffer.
- **Untrusted input.** Any number may be given: a point that is not finite leaves its segment out. What costs too much is
  refused with `ImageLimitExceededException`; the canvas can be used further afterwards.
- **Threads.** One thread uses a canvas at a time. Paths, pens, paints and masks never change and may be shared.

## Where it comes from

- `Rasterization` is FreeType 2.15.0's smooth rasterizer (`ftgrays.c`): the same coverage, bit for bit, on
  `graphics/coverage`. Like FreeType's, a half covered pixel is 127 or 128 by the direction of its edge.
- `Stroking` is Skia's stroker through tiny-skia-path 0.12.0, in double precision; its outlines agree with Skia 144's on
  `graphics/strokes`.
- Paints and blends agree with Skia 144 on `graphics/paints`. A radial gradient without a spread follows PDF 1.7, which
  paints an earlier circle where Skia paints none.
- `Compositing` and `PathOperations` are written for this module.
- `Svg` follows resvg and usvg 0.45.1; its filters, its style sheets and parts of its text layout are ported from them, and
  each such file names its origin.

The references are written by `coverage_reference.py`, `stroke_reference.py`, `paint_reference.py`, `glyph_reference.py`,
`color_glyph_reference.py` and `bitmap_glyph_reference.py` of `tools/graphics` (a C compiler, skia-python and freetype-py); each
has a `--check`. The fuzz targets are `graphics-canvas`, for colour glyphs and bitmaps `graphics-glyphs`, and for SVG `svg-draw`.
