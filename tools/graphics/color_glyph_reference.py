#!/usr/bin/env python3
"""The pictures Skia draws of the colour glyphs of tests/assets/verification/graphics/color-glyphs.

Usage: color_glyph_reference.py [--check]

Needs skia-python 144.1 and numpy. The fonts are the COLR version 1 test fonts of https://github.com/googlefonts/color-fonts at
e830e042b0e93fd5b0197a7fe9f0398f6d87f467 (Apache License 2.0). scenes.txt has a line `NAME FONT SIZE AXIS=VALUE ...` for each scene;
a scene draws every glyph of the font, unhinted, each in a cell of its own of CELL by CELL pixels with its origin at ORIGIN, in the
opaque text colour TEXT, as Skia fades the whole glyph by an alpha of it. pictures.bin.gz holds red, green, blue and alpha of the pixels, multiplied by the alpha, glyph after glyph.
The circles of these fonts are quarters wound in
opposite ways; at 20 pixels an em their seams fall between pixels. --check compares both files with the committed ones and lets a number differ by one.
"""
import argparse, gzip, pathlib, sys

import numpy
import skia

OUT = pathlib.Path(__file__).resolve().parents[2] / "tests/assets/verification/graphics/color-glyphs"
CELL, ORIGIN, TEXT = 32, (5, 25), (20, 120, 60, 255)
FIXED, VARIABLE = "test_glyphs-glyf_colr_1.ttf", "test_glyphs-glyf_colr_1_variable.ttf"


def scenes(axes):
    # Skia reads fonts with FreeType, which gets the 32-bit deltas of a transform (TR..) wrong.
    axes = [axis for axis in axes if not tag_of(axis.tag).startswith("TR")]
    # Below their defaults the radii (GRR.) would be negative.
    low = {axis.tag: between(axis, axis.min, 0.6) for axis in axes if not tag_of(axis.tag).startswith("GRR")}
    high = {axis.tag: between(axis, axis.max, 0.3) for axis in axes}
    return [("fixed", FIXED, 20, {}), ("default", VARIABLE, 20, {}), ("low", VARIABLE, 20, low), ("high", VARIABLE, 20, high)]


def between(axis, end, share):
    start = getattr(axis, "def")
    return start + (end - start) * share


def tag_of(number):
    return number.to_bytes(4, "big").decode() if isinstance(number, int) else str(number)


def draw(typeface, size):
    font = skia.Font(typeface, size)
    font.setHinting(skia.FontHinting.kNone)
    font.setSubpixel(True)
    font.setEdging(skia.Font.Edging.kAntiAlias)
    paint = skia.Paint(AntiAlias=True, Color=skia.ColorSetARGB(TEXT[3], *TEXT[:3]))
    pictures = []
    for glyph in range(typeface.countGlyphs()):
        surface = skia.Surface.MakeRaster(skia.ImageInfo.Make(CELL, CELL, skia.kRGBA_8888_ColorType, skia.kPremul_AlphaType))
        canvas = surface.getCanvas()
        canvas.clear(0)
        builder = skia.TextBlobBuilder()
        builder.allocRunPos(font, [glyph], [skia.Point(*ORIGIN)])
        canvas.drawTextBlob(builder.make(), 0, 0, paint)
        pixels = numpy.zeros((CELL, CELL, 4), numpy.uint8)
        assert surface.readPixels(skia.ImageInfo.Make(CELL, CELL, skia.kRGBA_8888_ColorType, skia.kPremul_AlphaType), pixels, CELL * 4)
        pictures.append(pixels)
    return numpy.stack(pictures)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true")
    check = parser.parse_args().check
    axes = skia.Typeface.MakeFromFile(str(OUT / VARIABLE)).getVariationDesignParameters()
    lines, pictures = [], []
    for name, file, size, values in scenes(axes):
        typeface = skia.Typeface.MakeFromFile(str(OUT / file))
        if values:
            position = skia.FontArguments.VariationPosition
            coordinates = position.Coordinates([position.Coordinate(tag, value) for tag, value in values.items()])
            typeface = typeface.makeClone(skia.FontArguments().setVariationDesignPosition(position(coordinates)))
        lines.append(" ".join([name, file, str(size)] + [f"{tag_of(tag)}={value:.6g}" for tag, value in values.items()]))
        pictures.append(draw(typeface, size))
    text, data = "\n".join(lines) + "\n", numpy.concatenate(pictures)
    if check:
        kept = numpy.frombuffer(gzip.decompress((OUT / "pictures.bin.gz").read_bytes()), numpy.uint8).reshape(data.shape)
        same = (OUT / "scenes.txt").read_text() == text and numpy.abs(kept.astype(int) - data).max() <= 1
        print("ok" if same else "the references differ from the committed ones")
        return 0 if same else 1
    (OUT / "scenes.txt").write_text(text)
    (OUT / "pictures.bin.gz").write_bytes(gzip.compress(data.tobytes(), 9, mtime=0))
    print(f"{len(lines)} scenes, {len(data)} glyphs")
    return 0


if __name__ == "__main__":
    sys.exit(main())
