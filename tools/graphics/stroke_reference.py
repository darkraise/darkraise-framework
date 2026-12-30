#!/usr/bin/env python3
"""The stroke scenes of tests/assets/verification/graphics/strokes, and the coverage of Skia's outlines of them.

Usage: stroke_reference.py [--check] --freetype DIR

Needs skia-python 144.1. Skia turns each stroke into an outline, which FreeType's rasterizer
covers (coverage_reference.py) at eight times the size, and 8 by 8 pixels are averaged into one: Skia's own anti-aliasing is
not the exact area, and FreeType's flattening of curves then does not show. A scene is a line
`scene NAME WIDTH HEIGHT`, a line `pen WIDTH CAP JOIN MITER OFFSET DASHES|-`, a line `matrix M11 M12 M21 M22 TX TY` and the
path in its own units. --check compares both files with the committed ones.
"""
import argparse, math, pathlib, random, sys

import numpy
import skia

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import coverage_reference as reference

OUT = reference.ROOT / "tests/assets/verification/graphics/strokes"
CAPS = {"butt": skia.Paint.kButt_Cap, "round": skia.Paint.kRound_Cap, "square": skia.Paint.kSquare_Cap}
JOINS = {"miter": skia.Paint.kMiter_Join, "round": skia.Paint.kRound_Join, "bevel": skia.Paint.kBevel_Join}
IDENTITY = (1, 0, 0, 1, 0, 0)
SCALE = 8


def scenes():
    out = []

    def add(name, path, width=6, cap="butt", join="miter", miter=4, dashes=(), offset=0, matrix=IDENTITY, size=(64, 64)):
        out.append(dict(name=name, path=path, width=width, cap=cap, join=join, miter=miter, dashes=dashes, offset=offset, matrix=matrix, size=size))

    corner = [("M", 10, 50), ("L", 32, 12), ("L", 54, 50)]
    sharp = [("M", 10, 20), ("L", 50, 30), ("L", 10, 40)]
    for join in JOINS:
        for cap in CAPS:
            add(f"corner-{join}-{cap}", corner, width=9, cap=cap, join=join)
        add(f"sharp-{join}", sharp, join=join, miter=10)
        add(f"closed-{join}", [("M", 14, 14), ("L", 50, 18), ("L", 44, 50), ("L", 16, 40), ("Z",)], width=10, join=join)
        add(f"back-{join}", [("M", 12, 32), ("L", 52, 32), ("L", 24, 32)], width=9, join=join, cap="round")
    add("miter-past-limit", sharp, miter=2)
    add("miter-limit-one", corner, miter=1)
    add("curves", [("M", 8, 50), ("C", 8, 0, 56, 0, 56, 50), ("Q", 32, 20, 8, 58)], width=5, join="round")
    add("tight-curve", [("M", 20, 50), ("C", 20, 4, 44, 4, 44, 50)], width=22, cap="square")
    add("cusp", [("M", 10, 50), ("C", 60, 8, 4, 8, 54, 50)], width=6)
    add("loop", [("M", 10, 54), ("C", 80, 4, -16, 4, 54, 54)], width=4, cap="round")
    add("inflection", [("M", 6, 32), ("C", 30, -20, 34, 84, 58, 32)], width=8)
    add("flat-quadratic", [("M", 10, 32), ("Q", 70, 32, 30, 32)], width=8)
    add("flat-cubic", [("M", 20, 20), ("C", 70, 45, -6, 7, 44, 32)], width=6)
    add("control-on-end", [("M", 10, 10), ("C", 10, 10, 50, 10, 50, 50), ("C", 50, 60, 20, 54, 20, 54)], width=7)
    add("dot-round", [("M", 32, 32), ("L", 32, 32)], width=20, cap="round")
    add("dot-square", [("M", 32, 32), ("L", 32, 32)], width=20, cap="square")
    add("dot-closed", [("M", 32, 32), ("Z",)], width=20, cap="round")
    add("dot-butt", [("M", 32, 32), ("L", 32, 32), ("M", 5, 5), ("L", 9, 9)], width=8)
    add("repeated-points", [("M", 10, 10), ("L", 10, 10), ("L", 50, 10), ("L", 50, 10), ("L", 50, 50)], width=8, cap="square")
    add("circle", [("M", 54, 32), ("C", 54, 44.15, 44.15, 54, 32, 54), ("C", 19.85, 54, 10, 44.15, 10, 32), ("C", 10, 19.85, 19.85, 10, 32, 10), ("C", 44.15, 10, 54, 19.85, 54, 32), ("Z",)], width=7)
    add("two-contours", [("M", 6, 6), ("L", 58, 6), ("M", 6, 30), ("L", 58, 30), ("L", 32, 56), ("Z",)], width=5, join="round")

    add("uneven-scale", [("M", 2, 2), ("L", 14, 2), ("L", 14, 10), ("Z",)], width=1.5, matrix=(4, 0, 0, 5, 0, 4))
    add("skewed", [("M", 2, 8), ("C", 4, 0, 10, 0, 12, 8)], width=2, cap="round", matrix=(4, 1.5, 0, 4, 0, 10))
    add("scaled-up", [("M", 0.1, 0.5), ("C", 0.1, 0, 0.9, 0, 0.9, 0.5), ("L", 0.5, 0.9)], width=0.1, join="round", matrix=(64, 0, 0, 64, 0, 0))
    add("scaled-down", [("M", 1000, 5000), ("C", 1000, 0, 5400, 0, 5400, 5000)], width=500, matrix=(0.01, 0, 0, 0.01, 0, 0))
    add("mirrored", corner, width=7, matrix=(-1, 0, 0, 1, 64, 0))
    add("thin", corner, width=0.4)

    wave = [("M", 4, 40), ("C", 20, -10, 40, 90, 60, 20)]
    for cap in CAPS:
        add(f"dash-line-{cap}", [("M", 4, 20), ("L", 60, 20), ("L", 60, 50)], width=5, cap=cap, dashes=(9, 8))
        add(f"dash-wave-{cap}", wave, width=5, cap=cap, dashes=(6, 9), offset=4)
    square = [("M", 10, 10), ("L", 54, 10), ("L", 54, 54), ("L", 10, 54), ("Z",)]
    add("dash-closed", square, width=6, dashes=(12, 7), offset=5)
    add("dash-closed-starts-off", square, width=6, dashes=(12, 7), offset=15)
    add("dash-uneven", square, width=4, dashes=(10, 3, 2, 3), offset=-7)
    add("dash-longer-than-path", wave, width=6, dashes=(500, 10), offset=20)
    add("dash-tiny", wave, width=6, dashes=(1, 1))
    add("dash-scaled", [("M", 1, 1), ("Q", 15, 1, 15, 15)], width=1, dashes=(2, 1.5), matrix=(4, 0, 0, 4, 0, 0))

    rng = random.Random(144)
    for i in range(24):
        path = [("M", rng.uniform(5, 59), rng.uniform(5, 59))]
        for _ in range(rng.choice((2, 3, 4))):
            kind = rng.choice("LQC")
            path.append((kind, *(round(rng.uniform(5, 59), 2) for _ in range({"L": 2, "Q": 4, "C": 6}[kind]))))
        path[0] = ("M", *(round(v, 2) for v in path[0][1:]))
        if i % 3 == 0:
            path.append(("Z",))
        add(f"random-{i:02}", path, width=rng.choice((1, 2.5, 5, 11)), cap=rng.choice(list(CAPS)), join=rng.choice(list(JOINS)), dashes=((7, 5) if i % 4 == 3 else ()))
    return out


def outline(scene):
    path = skia.Path()
    for verb, *p in scene["path"]:
        {"M": path.moveTo, "L": path.lineTo, "Q": path.quadTo, "C": path.cubicTo, "Z": path.close}[verb](*p)
    paint = skia.Paint(Style=skia.Paint.kStroke_Style, StrokeWidth=scene["width"], StrokeMiter=scene["miter"])
    paint.setStrokeCap(CAPS[scene["cap"]])
    paint.setStrokeJoin(JOINS[scene["join"]])
    if scene["dashes"]:
        paint.setPathEffect(skia.DashPathEffect.Make(list(scene["dashes"]), scene["offset"]))
    a, b, c, d, tx, ty = scene["matrix"]
    result = skia.Path()
    paint.getFillPath(path, result, None, 16 * max(math.hypot(a, c), math.hypot(b, d)))
    result.transform(skia.Matrix.MakeAll(a * SCALE, b * SCALE, tx * SCALE, c * SCALE, d * SCALE, ty * SCALE, 0, 0, 1))
    return result


def fixed(path):
    lines = []

    def step(letter, *points):
        lines.append(letter + " " + " ".join(f"{math.floor(p.x() * 64 + 0.5)} {math.floor(p.y() * 64 + 0.5)}" for p in points))

    for verb, points in path:
        if verb == skia.Path.kMove_Verb:
            step("M", points[0])
        elif verb == skia.Path.kLine_Verb:
            step("L", points[1])
        elif verb == skia.Path.kQuad_Verb:
            step("Q", *points[1:3])
        elif verb == skia.Path.kCubic_Verb:
            step("C", *points[1:4])
        elif verb == skia.Path.kConic_Verb:
            raise SystemExit("a conic was not converted")
    return lines


def without_conics(path):
    """The path's steps with each conic as eight quadratics."""
    iterator = skia.Path.Iter(path, False)
    while True:
        verb, points = iterator.next()
        if verb == skia.Path.kDone_Verb:
            return
        if verb != skia.Path.kConic_Verb:
            yield verb, points
            continue
        quads = skia.Path.ConvertConicToQuads(points[0], points[1], points[2], iterator.conicWeight(), 3)
        for i in range(0, len(quads) - 2, 2):
            yield skia.Path.kQuad_Verb, quads[i : i + 3]


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--freetype", type=pathlib.Path, required=True)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    ours, theirs = [], []
    for scene in scenes():
        width, height = scene["size"]
        ours.append(f"scene {scene['name']} {width} {height}")
        dashes = ",".join(map(str, scene["dashes"])) or "-"
        ours.append(f"pen {scene['width']} {scene['cap']} {scene['join']} {scene['miter']} {scene['offset']} {dashes}")
        ours.append("matrix " + " ".join(map(str, scene["matrix"])))
        ours.extend(" ".join(map(str, step)) for step in scene["path"])
        theirs.append(f"scene {scene['name']} {width * SCALE} {height * SCALE} nonzero")
        theirs.extend(fixed(without_conics(outline(scene))))
    large = numpy.frombuffer(reference.render(args.freetype, "\n".join(theirs) + "\n"), numpy.uint8)
    coverage, at = b"", 0
    for scene in scenes():
        width, height = scene["size"]
        size = width * height * SCALE * SCALE
        blocks = large[at : at + size].reshape(height, SCALE, width, SCALE)
        coverage += ((blocks.sum(axis=(1, 3), dtype=numpy.uint32) + SCALE * SCALE // 2) // (SCALE * SCALE)).astype(numpy.uint8).tobytes()
        at += size
    return reference.publish(OUT, "\n".join(ours) + "\n", coverage, args.check)


if __name__ == "__main__":
    sys.exit(main())
