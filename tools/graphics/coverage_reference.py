#!/usr/bin/env python3
"""The coverage scenes of tests/assets/verification/graphics/coverage and FreeType's coverage of them.

Usage: coverage_reference.py [--check] --freetype DIR

DIR is the unpacked source of FreeType 2.15.0, of which only the base and smooth modules are compiled. `scenes.txt` is written
from a fixed seed: a line `scene NAME WIDTH HEIGHT RULE`, then the path in 26.6 fixed point with y pointing down.
`coverage.bin.gz` holds every scene's coverage, one byte a pixel, row by row from the top, scene after scene. --check
compares both with the committed files.
"""
import argparse, gzip, pathlib, random, subprocess, sys, tempfile

ROOT = pathlib.Path(__file__).resolve().parents[2]
OUT = ROOT / "tests/assets/verification/graphics/coverage"

DRIVER = r"""
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ft2build.h>
#include FT_FREETYPE_H
#include FT_MODULE_H
#include FT_OUTLINE_H
#define MAX 60000
static FT_Vector points[MAX]; static unsigned char tags[MAX]; static unsigned short contours[MAX];
static int n, c;
static void add(long x, long y, int tag) { if (n >= MAX) exit(3); points[n].x = x; points[n].y = y; tags[n++] = tag; }
static void end(void) { if (n > 0 && (c == 0 || contours[c - 1] != n - 1)) contours[c++] = n - 1; }
static int w, h, rule;
static void flush(FT_Library library) {
  if (!w) return;
  end();
  unsigned char *buffer = calloc(w, h);
  FT_Outline o; memset(&o, 0, sizeof o);
  o.n_contours = c; o.n_points = n; o.points = points; o.tags = tags; o.contours = contours;
  o.flags = rule ? FT_OUTLINE_EVEN_ODD_FILL : 0;
  FT_Bitmap b; memset(&b, 0, sizeof b);
  b.rows = h; b.width = w; b.pitch = -w; b.buffer = buffer;
  b.num_grays = 256; b.pixel_mode = FT_PIXEL_MODE_GRAY;
  int e = FT_Outline_Get_Bitmap(library, &o, &b);
  if (e) { fprintf(stderr, "error %d\n", e); exit(4); }
  fwrite(buffer, 1, (size_t)w * h, stdout);
  free(buffer); n = c = 0;
}
int main(void) {
  char op[32], name[64]; long a[6]; FT_Library library;
  if (FT_Init_FreeType(&library)) return 7;
  while (scanf("%31s", op) == 1) {
    if (!strcmp(op, "scene")) { flush(library); char r[16]; if (scanf("%63s %d %d %15s", name, &w, &h, r) != 4) return 5; rule = r[0] == 'e'; }
    else if (*op == 'M') { end(); scanf("%ld %ld", a, a + 1); add(a[0], a[1], FT_CURVE_TAG_ON); }
    else if (*op == 'L') { scanf("%ld %ld", a, a + 1); add(a[0], a[1], FT_CURVE_TAG_ON); }
    else if (*op == 'Q') { scanf("%ld %ld %ld %ld", a, a + 1, a + 2, a + 3); add(a[0], a[1], FT_CURVE_TAG_CONIC); add(a[2], a[3], FT_CURVE_TAG_ON); }
    else if (*op == 'C') { scanf("%ld %ld %ld %ld %ld %ld", a, a + 1, a + 2, a + 3, a + 4, a + 5);
      add(a[0], a[1], FT_CURVE_TAG_CUBIC); add(a[2], a[3], FT_CURVE_TAG_CUBIC); add(a[4], a[5], FT_CURVE_TAG_ON); }
    else return 6;
  }
  flush(library); return 0;
}
"""


def scenes():
    rng = random.Random(20261226)
    out = []

    def scene(name, width, height, rule, contours):
        out.append(f"scene {name} {width} {height} {rule}")
        for contour in contours:
            out.extend(" ".join(str(part) for part in step) for step in contour)

    def polygon(points):
        return [("M", *points[0])] + [("L", *p) for p in points[1:]]

    both = ("nonzero", "evenodd")
    # Corners and edges exactly on pixel borders, in every direction.
    diamond = [(320, 0), (640, 320), (320, 640), (0, 320)]
    scene("diamond-cw", 10, 10, "nonzero", [polygon(diamond)])
    scene("diamond-ccw", 10, 10, "nonzero", [polygon(diamond[::-1])])
    scene("pixel-aligned", 8, 8, "nonzero", [polygon([(64, 64), (448, 64), (448, 448), (64, 448)])])
    scene("slopes", 16, 16, "evenodd", [polygon([(0, 0), (1024, 512), (0, 1024), (512, 0), (1024, 1024), (0, 512), (1024, 0), (512, 1024)])])
    scene("hidden-left-right", 6, 6, "nonzero", [polygon([(-6400, 64), (6400, 128), (6400, 256), (-6400, 320)])])
    scene("hidden-above-below", 6, 6, "nonzero", [polygon([(64, -9000), (128, 9000), (256, 9000), (320, -9000)])])
    scene("covers-all", 5, 5, "nonzero", [polygon([(-5000, -5000), (5000, -5000), (5000, 5000), (-5000, 5000)])])

    for i in range(36):
        size = rng.choice((9, 24, 40, 63, 64, 65, 100))
        reach = rng.choice((0, 0, 64 * 8, 64 * 200))
        grid = rng.choice((1, 1, 16, 32, 64))
        def at():
            return round(rng.randint(-reach, size * 64 + reach) / grid) * grid
        kind = ("lines", "conics", "cubics", "mixed")[i % 4]
        contours = []
        for _ in range(rng.choice((1, 1, 2, 5))):
            contour = [("M", at(), at())]
            for _ in range(rng.choice((2, 3, 7, 20))):
                step = kind if kind != "mixed" else rng.choice(("lines", "conics", "cubics"))
                count = {"lines": 1, "conics": 2, "cubics": 3}[step]
                contour.append(({"lines": "L", "conics": "Q", "cubics": "C"}[step], *(at() for _ in range(count * 2))))
            contours.append(contour)
        for rule in both:
            scene(f"{kind}-{i:02}-{rule}", size, size + rng.choice((0, 3)), rule, contours)

    # Many thin slivers: every crossing is close to a corner.
    slivers = [polygon([(x * 7, 0), (x * 7 + 5, 0), (x * 11, 64 * 70)]) for x in range(120)]
    scene("slivers", 70, 70, "nonzero", slivers)
    scene("wide", 700, 5, "nonzero", [polygon([(0, 10), (64 * 700, 300), (0, 310)]), polygon([(64 * 700, 0), (0, 77), (64 * 650, 90)])])
    scene("tall", 5, 300, "evenodd", [polygon([(10, 0), (300, 64 * 300), (310, 0)]), polygon([(0, 64 * 300), (77, 0), (90, 64 * 250)])])
    return "\n".join(out) + "\n"


def render(freetype, text):
    """FreeType's coverage of the scenes of a text, one byte a pixel."""
    with tempfile.TemporaryDirectory() as folder:
        driver = pathlib.Path(folder, "driver.c")
        driver.write_text(DRIVER)
        exe = pathlib.Path(folder, "driver")
        source = freetype.resolve()
        modules = pathlib.Path(folder, "modules.h")
        modules.write_text("FT_USE_MODULE( FT_Renderer_Class, ft_smooth_renderer_class )\n")
        units = [source / "src" / unit for unit in ("base/ftsystem.c", "base/ftinit.c", "base/ftdebug.c", "base/ftbase.c", "smooth/smooth.c")]
        flags = ["-O2", "-w", "-DFT2_BUILD_LIBRARY", f'-DFT_CONFIG_MODULES_H="{modules}"', f"-I{source / 'include'}"]
        subprocess.run(["cc", *flags, "-o", exe, driver, *units], check=True, timeout=300)
        return subprocess.run([exe], input=text.encode(), stdout=subprocess.PIPE, check=True, timeout=120).stdout


def publish(folder, text, coverage, check):
    """Writes scenes.txt and coverage.bin.gz, or compares them with what the folder holds."""
    if check:
        same = (folder / "scenes.txt").read_text() == text and gzip.decompress((folder / "coverage.bin.gz").read_bytes()) == coverage
        print("coverage reference:", "same" if same else "DIFFERENT")
        return 0 if same else 1
    folder.mkdir(parents=True, exist_ok=True)
    (folder / "scenes.txt").write_text(text)
    (folder / "coverage.bin.gz").write_bytes(gzip.compress(coverage, 9, mtime=0))
    print(f"{text.count('scene ') or text.count(chr(10))} scenes, {len(coverage)} pixels")
    return 0


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--freetype", type=pathlib.Path, required=True)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    text = scenes()
    return publish(OUT, text, render(args.freetype, text), args.check)


if __name__ == "__main__":
    sys.exit(main())
