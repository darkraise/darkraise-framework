#!/usr/bin/env python3
"""Writes src/Darkraise/Pdf/Color/Data/colors.bin from PDFium's sources, never by hand.

    color_generate.py PDFIUM [--out FILE]

PDFIUM is a checkout of https://pdfium.googlesource.com/pdfium/ at the commit named in COMMIT, of which only
core/fpdfapi/page/cpdf_colorspace.cpp and core/fxge/dib/cfx_cmyk_to_srgb.cpp are read. The file holds the bytes

    192, 208    sRGB levels of linear light: of the lowest 192 of 1,024 steps, then of every fourth step from there
    9^4 * 3     red, green and blue of cyan, magenta, yellow and black in steps of an eighth, black running fastest
"""

import argparse
import re
from pathlib import Path

COMMIT = "5f9b5daac01fad24c0d6604d120922ce10a7b910"


def read_table(text, name, end, count):
    body = re.search(name + r"\b[^=]*=\s*(.*?)" + end, text, flags=re.S)[1]
    values = [int(value) for value in re.findall(r"\b\d+\b", re.sub(r"//[^\n]*|to_array<[^>]*>", "", body))]
    if len(values) != count:
        raise SystemExit(f"{name} has {len(values)} numbers, not {count}")
    return bytes(values)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("pdfium", type=Path)
    default = Path(__file__).resolve().parents[2] / "src/Darkraise/Pdf/Color/Data/colors.bin"
    parser.add_argument("--out", type=Path, default=default)
    arguments = parser.parse_args()
    spaces = (arguments.pdfium / "core/fpdfapi/page/cpdf_colorspace.cpp").read_text(encoding="utf-8")
    inks = (arguments.pdfium / "core/fxge/dib/cfx_cmyk_to_srgb.cpp").read_text(encoding="utf-8")
    arguments.out.parent.mkdir(parents=True, exist_ok=True)
    arguments.out.write_bytes(
        read_table(spaces, "kSRGBSamples1", r"\}\)", 192)
        + read_table(spaces, "kSRGBSamples2", r"\}\)", 208)
        + read_table(inks, "kCMYK", r"\}\};", 9**4 * 3)
    )


if __name__ == "__main__":
    main()
