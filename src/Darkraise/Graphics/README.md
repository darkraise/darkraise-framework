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

The references are written by `tools/graphics/coverage_reference.py`, `stroke_reference.py` and `paint_reference.py` (a C
compiler and skia-python); each has a `--check`. The fuzz target is `graphics-canvas`.
