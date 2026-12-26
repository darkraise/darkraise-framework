#!/usr/bin/env python3
"""The paint scenes of tests/assets/verification/graphics/paints, and the colours Skia gives them.

Usage: paint_reference.py [--check]

Needs skia-python 144.1 and numpy. A scene is a line `scene NAME WIDTH HEIGHT`, a line `matrix M11 M12 M21 M22 TX TY` (from the
paint to the pixels), a line for the paint and, for a gradient, its stops as `stop OFFSET R G B A`. colors.bin.gz holds red, green,
blue and alpha of the pixels in rows 1, 5, 9 and so on, multiplied by the alpha, as 16-bit little-endian numbers. --check compares both files with the
committed ones and lets a number differ by one.
"""
import argparse, gzip, math, pathlib, sys

import numpy
import skia

OUT = pathlib.Path(__file__).resolve().parents[2] / "tests/assets/verification/graphics/paints"
SPREADS = {"Pad": skia.TileMode.kClamp, "Repeat": skia.TileMode.kRepeat, "Reflect": skia.TileMode.kMirror, "None": skia.TileMode.kDecal}
TILES = {"None": skia.TileMode.kDecal, "Clamp": skia.TileMode.kClamp, "Repeat": skia.TileMode.kRepeat, "Mirror": skia.TileMode.kMirror}
BLENDS = "Normal Multiply Screen Overlay Darken Lighten ColorDodge ColorBurn HardLight SoftLight Difference Exclusion Hue Saturation Color Luminosity".split()
IDENTITY = (1, 0, 0, 1, 0, 0)
TURNED = (0.8, -0.6, 0.6, 0.8, 10, -8)
SKEWED = (1.5, 0.4, -0.2, 0.7, -6, 9)
TWO = [(0, 255, 0, 0, 255), (1, 0, 0, 255, 255)]
FIVE = [(0, 255, 0, 0, 255), (0.2, 255, 255, 0, 128), (0.2, 0, 128, 0, 255), (0.7, 0, 0, 255, 26), (1, 255, 255, 255, 255)]
INSIDE = [(0.3, 10, 200, 90, 255), (0.6, 240, 20, 60, 200)]
MANY = [(i / 12, (i * 97) % 256, (i * 41) % 256, (i * 151) % 256, 255 - i * 9) for i in range(13)]


def picture():
    """The picture the image scenes paint with, 9 by 7 pixels, the same formula as in the test."""
    y, x = numpy.mgrid[0:7, 0:9]
    straight = numpy.stack([(x * 83 + y * 31) % 256, (x * 29 + y * 121) % 256, (x * 7 + y * 53) % 256, 255 - (x * 59 + y * 17) % 200], 2)
    color = straight.astype(numpy.float32) / 255
    color[..., :3] *= color[..., 3:]
    return color


def scenes():
    out = []

    def add(name, paint, stops=(), matrix=IDENTITY):
        out.append((name, matrix, paint, stops))

    for spread in SPREADS:
        add(f"linear-{spread}", ("linear", 12, 10, 40, 30, spread), FIVE)
        add(f"linear-inside-{spread}", ("linear", 20, 0, 44, 0, spread), INSIDE)
        add(f"radial-{spread}", ("radial", 32, 30, 0, 32, 30, 20, spread), FIVE)
        add(f"radial-ring-{spread}", ("radial", 32, 32, 10, 32, 32, 24, spread), TWO)
        add(f"radial-focal-{spread}", ("radial", 26, 26, 0, 32, 32, 22, spread), FIVE)
        add(f"radial-inner-circle-{spread}", ("radial", 26, 30, 5, 32, 32, 22, spread), MANY)
        if spread != "None":
            # Without a spread Skia leaves out a point whose last circle is past the end, and PDF paints an earlier one.
            add(f"radial-cone-{spread}", ("radial", 16, 32, 4, 46, 30, 12, spread), FIVE)
            add(f"radial-strip-{spread}", ("radial", 16, 20, 9, 46, 36, 9, spread), TWO)
        add(f"radial-shrinks-{spread}", ("radial", 30, 32, 22, 38, 30, 3, spread), TWO)
        add(f"conic-part-{spread}", ("conic", 30, 34, 0.7, 4.1, spread), FIVE)
    add("linear-turned", ("linear", 8, 8, 50, 20, "Repeat"), MANY, TURNED)
    add("linear-skewed", ("linear", 8, 8, 50, 20, "Pad"), MANY, SKEWED)
    add("radial-turned", ("radial", 20, 24, 0, 28, 30, 20, "Reflect"), FIVE, SKEWED)
    add("conic", ("conic", 32, 32, 0, 2 * math.pi, "Pad"), MANY)
    add("conic-skewed", ("conic", 32, 32, 0, 2 * math.pi, "Pad"), FIVE, SKEWED)
    for sampling in ("Linear", "Nearest"):
        for tile in TILES:
            add(f"image-{sampling}-{tile}", ("image", tile, tile, sampling), matrix=(3.3, 0, 0, 2.7, 9.23, 13.61))
        add(f"image-{sampling}-turned", ("image", "Repeat", "Mirror", sampling), matrix=(2.4, -1.7, 1.9, 2.2, 11.3, 8.1))
    add("image-as-it-is", ("image", "Repeat", "Repeat", "Linear"), matrix=(1, 0, 0, 1, 3, 5))
    add("image-turned-by-90", ("image", "Repeat", "Repeat", "Linear"), matrix=(0, -1, 1, 0, 68, 5))
    for blend in BLENDS:
        # The stops make a gradient from left to right, and the same one backwards from top to bottom lies on it.
        add(f"blend-{blend}", ("blend", blend), MANY)
    return out


def shader(paint, stops, matrix):
    a, b, c, d, tx, ty = matrix
    local = skia.Matrix.MakeAll(a, b, tx, c, d, ty, 0, 0, 1)
    colors, offsets = [skia.ColorSetARGB(s[4], s[1], s[2], s[3]) for s in stops], [s[0] for s in stops]
    kind, *p = paint
    if kind == "linear":
        return skia.GradientShader.MakeLinear([skia.Point(p[0], p[1]), skia.Point(p[2], p[3])], colors, offsets, SPREADS[p[4]], 0, local)
    if kind == "radial":
        ends = skia.Point(p[0], p[1]), p[2], skia.Point(p[3], p[4]), p[5]
        return skia.GradientShader.MakeTwoPointConical(*ends, colors, offsets, SPREADS[p[6]], 0, local)
    if kind == "conic":
        angles = math.degrees(p[2]), math.degrees(p[3])
        return skia.GradientShader.MakeSweep(p[0], p[1], colors, offsets, SPREADS[p[4]], *angles, 0, local)
    image = skia.Image.fromarray(picture().copy(), skia.ColorType.kRGBA_F32_ColorType, skia.AlphaType.kPremul_AlphaType)
    filtering = skia.FilterMode.kLinear if p[2] == "Linear" else skia.FilterMode.kNearest
    return image.makeShader(TILES[p[0]], TILES[p[1]], skia.SamplingOptions(filtering), local)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    text, colors = [], []
    info = skia.ImageInfo.Make(64, 64, skia.ColorType.kRGBA_F32_ColorType, skia.AlphaType.kPremul_AlphaType)
    for name, matrix, paint, stops in scenes():
        text.append(f"scene {name} 64 64")
        text.append("matrix " + " ".join(map(str, matrix)))
        text.append(" ".join(map(str, paint)))
        text.extend("stop " + " ".join(map(str, stop)) for stop in stops)
        pixels = numpy.zeros((64, 64, 4), numpy.float32)
        canvas = skia.Surface.MakeRasterDirect(info, pixels)
        if paint[0] == "blend":
            mode = getattr(skia.BlendMode, "k" + {"Normal": "SrcOver"}.get(paint[1], paint[1]))
            canvas.getCanvas().drawPaint(skia.Paint(Shader=shader(("linear", 0, 0, 64, 0, "Pad"), stops, matrix)))
            canvas.getCanvas().drawPaint(skia.Paint(Shader=shader(("linear", 0, 64, 0, 0, "Pad"), stops, matrix), BlendMode=mode))
        else:
            canvas.getCanvas().drawPaint(skia.Paint(Shader=shader(paint, stops, matrix)))
        colors.append((numpy.clip(pixels[1::4], 0, 1) * 65535 + 0.5).astype("<u2"))
    text, colors = "\n".join(text) + "\n", numpy.stack(colors)
    if args.check:
        committed = numpy.frombuffer(gzip.decompress((OUT / "colors.bin.gz").read_bytes()), "<u2").reshape(colors.shape)
        same = (OUT / "scenes.txt").read_text() == text and numpy.abs(committed.astype(int) - colors).max() <= 1
        print("paint reference:", "same" if same else "DIFFERENT")
        return 0 if same else 1
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / "scenes.txt").write_text(text)
    (OUT / "colors.bin.gz").write_bytes(gzip.compress(colors.tobytes(), 9, mtime=0))
    print(len(colors), "scenes,", (OUT / "colors.bin.gz").stat().st_size, "bytes")
    return 0


if __name__ == "__main__":
    sys.exit(main())
