#!/usr/bin/env python3
"""Glyphs hinted by FreeType, for tests/assets/verification/graphics/hinting.

Usage: hinting_reference.py [--check | --fonts] --freetype DIR

DIR is the unpacked source of FreeType 2.15.0. Each line of `runs.txt` is `FONT SIZE AXES FIRST COUNT`: a font of
conformance/fonts/cases or of this folder, the 64ths of a pixel an em takes, the variation (`tag=value,...`, or `-`) and a
range of glyphs. `glyphs.txt.gz` holds a line for each run, `F SIZE`, and one for each glyph: `G ID ADVANCE COUNT`, the
points as `x,y,on` in 64ths of a pixel, `|` and the last point of each contour, as FT_LOAD_TARGET_NORMAL loads them. The
size is set again before each glyph, because FreeType otherwise leaves one glyph's twilight points to the next.
--check compares it with the committed file. --fonts, which needs fontTools, first makes the fonts of this folder again:
letters of Noto Sans whose programs are random instructions, as they are, moved across too, and under the name of a font
that FreeType knows to need that; and letters with random variations of the outlines and the control values.
"""
import argparse, gzip, pathlib, random, subprocess, sys, tempfile

from coverage_reference import ROOT
from glyph_reference import FONTS, MODULES, UNITS

OUT = ROOT / "tests/assets/verification/graphics/hinting"
SANS = FONTS / "truetype/noto-sans-regular.ttf"
LETTERS = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789&@%ÀÅÇÉÑÖÜáâäåçèêëïñôöùûüÿ½"

DRIVER = r"""
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ft2build.h>
#include FT_FREETYPE_H
#include FT_OUTLINE_H
#include FT_MULTIPLE_MASTERS_H
static void check(int e, const char *what) { if (e) { fprintf(stderr, "%s: error %d\n", what, e); exit(4); } }
int main(void) {
  FT_Library library; char font[600], axes[400]; int size, first, n;
  check(FT_Init_FreeType(&library), "init");
  while (scanf("%599s %d %399s %d %d", font, &size, axes, &first, &n) == 5) {
    FT_Face face; check(FT_New_Face(library, font, 0, &face), font);
    if (FT_HAS_MULTIPLE_MASTERS(face)) {
      FT_MM_Var *mm; check(FT_Get_MM_Var(face, &mm), "axes");
      FT_Fixed at[64];
      for (unsigned i = 0; i < mm->num_axis; i++) at[i] = mm->axis[i].def;
      if (strcmp(axes, "-")) for (char *t = strtok(axes, ","); t; t = strtok(0, ","))
        for (unsigned i = 0; i < mm->num_axis; i++)
          if (mm->axis[i].tag == FT_MAKE_TAG(t[0], t[1], t[2], t[3])) at[i] = (FT_Fixed)(atof(t + 5) * 65536);
      check(FT_Set_Var_Design_Coordinates(face, mm->num_axis, at), "location");
    }
    printf("F %d\n", size);
    if (first + n > face->num_glyphs) n = face->num_glyphs - first;
    for (int g = first; g < first + n; g++) {
      check(FT_Set_Char_Size(face, size, size, 72, 72), "size");
      check(FT_Load_Glyph(face, g, FT_LOAD_NO_BITMAP | FT_LOAD_NO_AUTOHINT | FT_LOAD_TARGET_NORMAL), "glyph");
      FT_Outline *o = &face->glyph->outline;
      printf("G %d %ld %d", g, face->glyph->metrics.horiAdvance, o->n_points);
      for (int i = 0; i < o->n_points; i++) printf(" %ld,%ld,%d", o->points[i].x, o->points[i].y, o->tags[i] & 1);
      printf(" |"); for (int i = 0; i < o->n_contours; i++) printf(" %d", o->contours[i]);
      printf("\n");
    }
    FT_Done_Face(face);
  }
  return 0;
}
"""

# How many values each instruction before 0x90 takes.
POPS = [int(digit) for digit in "000000222222000511111111001011111102011201211011000011111022002200212111222000012222221110221111222211111111111121111111220000110220012211322120"]

# Function and instruction definitions, branches that a program must close, and pushes, which are written apart.
APART = {0x1B, 0x1C, 0x2A, 0x2B, 0x2C, 0x2D, 0x40, 0x41, 0x4F, 0x58, 0x59, 0x78, 0x79, 0x89}
MOVES = bytes.fromhex("30312E2F32333435363738393A3B3C3E3F5D710F808182272948")


def push(*values):
    return bytes([0xB8 + len(values) - 1]) + b"".join((value & 0xFFFF).to_bytes(2, "big") for value in values) if values else b""


def program(points):
    pick = random.random

    def value():
        kind = pick()
        if kind < 0.6:
            return random.randrange(points)
        return random.randrange(150) if kind < 0.8 else random.randrange(-200, 200) if kind < 0.95 else random.randrange(-32768, 32768)

    code = b""
    for _ in range(random.randrange(3, 45)):
        kind = pick()
        if kind < 0.12:
            op = random.choice([0, 1, 0, 1, 2, 3, 4, 5, 14])
        elif kind < 0.3:
            op = random.randrange(0xC0, 0x100)
        elif kind < 0.45:
            op = random.choice(MOVES)
        elif kind < 0.47:
            code += push(value(), random.randrange(90)) + b"\x2B"
            continue
        elif kind < 0.49:
            code += push(1) + b"\x58" + push(value()) + b"\x2F\x1B" + push(value()) + b"\x2E\x59"
            continue
        elif kind < 0.5:
            code += push(random.randrange(3), random.randrange(2)) + bytes([random.choice([0x78, 0x79])])
            continue
        else:
            op = random.randrange(0x90)
        if op in APART:
            continue
        if op in (0x13, 0x14, 0x15, 0x16):
            values = [random.choice([0, 1, 1, 1, 2])]
        elif op == 0x17:
            count = random.randrange(1, 6)
            code += push(*[value() for _ in range(count)]) + push(count) + b"\x17"
            op, values = random.choice([0x32, 0x33, 0x39, 0x3C, 0x80]), []
        elif op in (0x5D, 0x71, 0x72, 0x73, 0x74, 0x75):
            count = random.randrange(1, 4)
            values = [part for _ in range(count) for part in (random.randrange(64), value())] + [count]
        elif op == 0x5F:
            values = [random.randrange(7)]
        elif op == 0x8E:
            values = [random.choice([0, 4]), 3]
        elif op == 0x88:
            values = [random.randrange(8192)]
        elif op >= 0xE0:
            values = [value(), random.randrange(150)]
        elif op >= 0xC0:
            values = [value()]
        elif op in (0x3A, 0x3B, 0x48):
            values = [value(), random.randrange(-300, 900)]
        else:
            values = [value() for _ in range(POPS[op])]
        code += push(*values) + bytes([op])
    return code


def letters(family):
    from fontTools.subset import Options, Subsetter
    from fontTools.ttLib import TTFont

    font = TTFont(SANS, recalcTimestamp=False)
    options = Options(layout_features=[], name_IDs=[1, 2, 4, 6], notdef_outline=True, hinting=True)
    subsetter = Subsetter(options)
    subsetter.populate(text=LETTERS)
    subsetter.subset(font)
    for record in font["name"].names:
        if record.nameID != 2:
            record.string = family.replace(" ", "") if record.nameID == 6 else family
    return font


def make_fonts():
    from fontTools.ttLib import newTable
    from fontTools.ttLib.tables._f_v_a_r import Axis
    from fontTools.ttLib.tables.TupleVariation import TupleVariation
    from fontTools.ttLib.tables.ttProgram import Program

    OUT.mkdir(parents=True, exist_ok=True)
    for seed, kind in enumerate(("plain", "native", "tricky")):
        random.seed(seed)
        font = letters("MingLiU Darkraise Test" if kind == "tricky" else f"Darkraise Test Programs {kind}")
        for name in font.getGlyphOrder():
            glyph = font["glyf"][name]
            if glyph.isComposite():
                glyph.program = Program()
                glyph.components[-1].flags |= 0x100
                glyph.program.fromBytecode(program(12))
            elif glyph.numberOfContours > 0:
                glyph.program.fromBytecode(program(len(glyph.coordinates) + 4))
        if kind == "native":
            prepare = font["prep"].program
            prepare.fromBytecode(bytes(prepare.getBytecode()) + bytes([0xB1, 4, 3, 0x8E]))
        font["maxp"].maxStackElements = 300
        font.save(OUT / f"programs-{kind}.ttf")

    random.seed(3)
    font = letters("Darkraise Test Varied Values")
    axis = Axis()
    axis.axisTag, axis.axisNameID, axis.minValue, axis.defaultValue, axis.maxValue = "wght", 1, 100, 400, 900
    font["fvar"] = axes = newTable("fvar")
    axes.axes, axes.instances = [axis], []
    count = len(font["cvt "].values)
    font["cvar"] = values = newTable("cvar")
    values.version = 0x00010000
    values.variations = [
        TupleVariation({"wght": (0, 1, 1)}, [i * 7 % 41 - 15 for i in range(count)]),
        TupleVariation({"wght": (-1, -1, 0)}, [None if i % 3 else i % 19 - 9 for i in range(count)]),
    ]
    font["gvar"] = outlines = newTable("gvar")
    outlines.version, outlines.reserved, outlines.variations = 1, 0, {}
    for name in font.getGlyphOrder():
        glyph = font["glyf"][name]
        points = (len(glyph.components) if glyph.isComposite() else len(getattr(glyph, "coordinates", []))) + 4
        moves = [(random.randint(-40, 40), random.randint(-30, 30)) for _ in range(points)]
        outlines.variations[name] = [TupleVariation({"wght": (0, 1, 1)}, moves)]
    font.save(OUT / "varied-values.ttf")


def runs():
    lines = []
    for size in (448, 576, 832, 1000):
        lines.append(f"truetype/noto-sans-regular.ttf {size} - 0 220")
        lines.append(f"truetype/noto-serif-regular.ttf {size} - 0 220")
        lines.append(f"variable/roboto-flex.ttf {size} - 0 100")
        lines.append(f"variable/roboto-flex.ttf {size} wght=780,wdth=110 0 100")
    for size in (576, 832, 1210):
        lines += [f"programs-{kind}.ttf {size} - 0 200" for kind in ("plain", "native", "tricky")]
    lines += ["varied-values.ttf 832 wght=700 0 200", "varied-values.ttf 1000 wght=250 0 200"]
    return "\n".join(lines) + "\n"


def load(freetype, text):
    with tempfile.TemporaryDirectory() as folder:
        folder = pathlib.Path(folder)
        (folder / "driver.c").write_text(DRIVER)
        (folder / "modules.h").write_text(MODULES)
        source = freetype.resolve()
        flags = ["-O2", "-w", "-DFT2_BUILD_LIBRARY", f'-DFT_CONFIG_MODULES_H="{folder / "modules.h"}"', f"-I{source / 'include'}"]
        units = [source / "src" / unit for unit in UNITS]
        subprocess.run(["cc", *flags, "-o", folder / "driver", folder / "driver.c", *units, "-lm"], check=True, timeout=300)
        lines = "".join(f"{(FONTS if '/' in line else OUT) / line}\n" for line in text.splitlines())
        return subprocess.run([folder / "driver"], input=lines.encode(), stdout=subprocess.PIPE, check=True, timeout=120).stdout


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--freetype", type=pathlib.Path, required=True)
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--fonts", action="store_true")
    arguments = parser.parse_args()
    if arguments.fonts:
        make_fonts()
    text = runs()
    glyphs = load(arguments.freetype, text)
    if arguments.check:
        same = (OUT / "runs.txt").read_text() == text and gzip.decompress((OUT / "glyphs.txt.gz").read_bytes()) == glyphs
        print("hinting reference:", "same" if same else "DIFFERENT")
        return 0 if same else 1
    (OUT / "runs.txt").write_text(text)
    (OUT / "glyphs.txt.gz").write_bytes(gzip.compress(glyphs, 9, mtime=0))
    print(f"{text.count(chr(10))} runs, {glyphs.count(b'G ')} glyphs")
    return 0


if __name__ == "__main__":
    sys.exit(main())
