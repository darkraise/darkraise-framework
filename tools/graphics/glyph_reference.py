#!/usr/bin/env python3
"""Text drawn by FreeType, for tests/assets/verification/graphics/glyphs.

Usage: glyph_reference.py [--check] --freetype DIR

DIR is the unpacked source of FreeType 2.15.0. Each scene of `scenes.txt` is a line `NAME FONT SIZE X Y WIDTH HEIGHT AXES GLYPHS`:
a font of conformance/fonts/cases, the pixels an em takes, the pen's start in 64ths of a pixel, the picture's size, the
variation (`tag=value`, or `-`) and the glyph ids, each drawn the default advance after the last one, rounded to a 64th.
`coverage.bin.gz` holds the coverage of the glyphs, unhinted, one byte a pixel, scene after scene, each glyph drawn
over the ones before it. --check compares both with the committed files.
"""
import argparse, pathlib, subprocess, sys, tempfile

from coverage_reference import ROOT, publish

OUT = ROOT / "tests/assets/verification/graphics/glyphs"
FONTS = ROOT / "tests/assets/verification/conformance/fonts/cases"

DRIVER = r"""
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ft2build.h>
#include FT_FREETYPE_H
#include FT_OUTLINE_H
#include FT_MULTIPLE_MASTERS_H
#include FT_ADVANCES_H
static void check(int e, const char *what) { if (e) { fprintf(stderr, "%s: error %d\n", what, e); exit(4); } }
int main(void) {
  FT_Library library; char font[600], axes[200]; int size, w, h, n; long x, y;
  check(FT_Init_FreeType(&library), "init");
  while (scanf("%599s %d %ld %ld %d %d %199s %d", font, &size, &x, &y, &w, &h, axes, &n) == 8) {
    FT_Face face; check(FT_New_Face(library, font, 0, &face), font);
    if (strcmp(axes, "-")) {
      FT_MM_Var *mm; check(FT_Get_MM_Var(face, &mm), "axes");
      FT_Fixed at[64]; char *tag = strtok(axes, "=");
      for (unsigned i = 0; i < mm->num_axis; i++) {
        at[i] = mm->axis[i].def;
        FT_ULong t = FT_MAKE_TAG(tag[0], tag[1], tag[2], tag[3]);
        if (mm->axis[i].tag == t) at[i] = (FT_Fixed)(atof(strchr(tag, 0) + 1) * 65536);
      }
      check(FT_Set_Var_Design_Coordinates(face, mm->num_axis, at), "location");
    }
    check(FT_Set_Char_Size(face, size * 64, size * 64, 72, 72), "size");
    unsigned char *out = calloc(w, h), *one = malloc(w * h);
    for (int i = 0; i < n; i++) {
      int glyph; if (scanf("%d", &glyph) != 1) return 5;
      check(FT_Load_Glyph(face, glyph, FT_LOAD_NO_HINTING | FT_LOAD_NO_BITMAP), "glyph");
      FT_Outline *o = &face->glyph->outline;
      FT_Outline_Translate(o, x, h * 64 - y);
      memset(one, 0, w * h);
      FT_Bitmap b; memset(&b, 0, sizeof b);
      b.rows = h; b.width = w; b.pitch = w; b.buffer = one; b.num_grays = 256; b.pixel_mode = FT_PIXEL_MODE_GRAY;
      check(FT_Outline_Get_Bitmap(library, o, &b), "draw");
      for (int k = 0; k < w * h; k++) out[k] = 255 - ((255 - out[k]) * (255 - one[k]) + 127) / 255;
      FT_Fixed advance; check(FT_Get_Advance(face, glyph, FT_LOAD_NO_SCALE, &advance), "advance");
      x += (long)((double)advance * size * 64 / face->units_per_EM + 0.5);
    }
    fwrite(out, 1, (size_t)w * h, stdout);
    free(out); free(one); FT_Done_Face(face);
  }
  return 0;
}
"""

UNITS = """base/ftsystem.c base/ftinit.c base/ftdebug.c base/ftbase.c base/ftmm.c base/ftbitmap.c smooth/smooth.c sfnt/sfnt.c
truetype/truetype.c cff/cff.c psaux/psaux.c psnames/psnames.c pshinter/pshinter.c gzip/ftgzip.c""".split()
MODULES = """FT_USE_MODULE( FT_Driver_ClassRec, tt_driver_class )
FT_USE_MODULE( FT_Driver_ClassRec, cff_driver_class )
FT_USE_MODULE( FT_Module_Class, psaux_module_class )
FT_USE_MODULE( FT_Module_Class, psnames_module_class )
FT_USE_MODULE( FT_Module_Class, pshinter_module_class )
FT_USE_MODULE( FT_Module_Class, sfnt_module_class )
FT_USE_MODULE( FT_Renderer_Class, ft_smooth_renderer_class )
"""


def scenes():
    fonts = {
        "truetype": ("truetype/noto-sans-regular.ttf", "-"),
        "cff": ("cff/noto-sans-regular.otf", "-"),
        "variable": ("variable/roboto-flex.ttf", "wght=780"),
        "cff2": ("cff2/darkraise-test-jp-vf.otf", "wght=700"),
    }
    out = []
    for name, (font, axes) in fonts.items():
        for size, start in ((9, 70), (13, 147), (32, 95), (120, 33)):
            glyphs = range(36, 46) if size < 100 else range(68, 72)
            width = size * 9 if size < 100 else 340
            out.append(f"{name}-{size} {font} {size} {start} {size * 64 + 21} {width} {size * 3 // 2} {axes} {','.join(map(str, glyphs))}")
    return "\n".join(out) + "\n"


def render(freetype, text):
    with tempfile.TemporaryDirectory() as folder:
        folder = pathlib.Path(folder)
        (folder / "driver.c").write_text(DRIVER)
        (folder / "modules.h").write_text(MODULES)
        source = freetype.resolve()
        flags = ["-O2", "-w", "-DFT2_BUILD_LIBRARY", f'-DFT_CONFIG_MODULES_H="{folder / "modules.h"}"', f"-I{source / 'include'}"]
        units = [source / "src" / unit for unit in UNITS]
        subprocess.run(["cc", *flags, "-o", folder / "driver", folder / "driver.c", *units, "-lm"], check=True, timeout=300)
        lines = []
        for line in text.splitlines():
            _, font, size, x, y, width, height, axes, glyphs = line.split()
            ids = glyphs.split(",")
            lines.append(f"{FONTS / font} {size} {x} {y} {width} {height} {axes} {len(ids)} {' '.join(ids)}")
        return subprocess.run([folder / "driver"], input="\n".join(lines).encode(), stdout=subprocess.PIPE, check=True, timeout=120).stdout


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--freetype", type=pathlib.Path, required=True)
    parser.add_argument("--check", action="store_true")
    arguments = parser.parse_args()
    text = scenes()
    return publish(OUT, text, render(arguments.freetype, text), arguments.check)


if __name__ == "__main__":
    sys.exit(main())
