#!/usr/bin/env python3
"""Builds the benchmark.jbig2 corpus: scanned text pages, each in the three codings the jbig2 rows time.

jbig2_corpus.py [--out DIR]

Draws three A4 pages at 300 dpi (2480x3508) in Noto Serif (tests/assets/verification/conformance/fonts), with the uneven
letter edges and the dust a scanner leaves, and writes each as <page>-generic.jb2 (jbig2enc, arithmetic generic region of
template 0), <page>-symbol.jb2 (jbig2enc -s, a symbol dictionary and a text region) and <page>-mmr.jb2 (an MMR generic
region over the T.6 data Pillow's libtiff writes). PDFium must decode the generic and MMR files to the drawn page. Then
it replaces <out>/images with the files and writes <out>/source.json. The default is the committed
tests/assets/verification/benchmark/jbig2. Needs Pillow and the tools of tools/conformance/jbig2_build.py.
"""

import argparse
import hashlib
import io
import json
import os
import random
import shutil
import subprocess
import sys
import tempfile

from PIL import Image, ImageChops, ImageDraw, ImageFont, TiffImagePlugin

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
ASSETS = os.path.join(ROOT, "tests", "assets", "verification")
sys.path.insert(0, os.path.join(ROOT, "tools", "conformance"))
import jbig2_build  # noqa: E402
import jbig2_reference as reference  # noqa: E402
import jbig2_writer as writer  # noqa: E402

FONT = os.path.join(ASSETS, "conformance", "fonts", "cases", "truetype", "noto-serif-regular.ttf")
WIDTH, HEIGHT, MARGIN = 2480, 3508, 240
# (name, text size in pixels, columns): 11, 9 and 8 points.
PAGES = (("letter", 46, 1), ("article", 38, 2), ("table", 33, 4))
WORDS = ("the page was read by a machine that keeps every mark it finds and stores each shape only once so that a long "
         "report becomes small enough to send while its letters stay as sharp as they were on paper because nothing is "
         "guessed or blurred in between Rows columns 1987 2026 (see figure 4) of an archive hold many such pages").split()
STRIP_OFFSETS, ROWS_PER_STRIP, STRIP_BYTE_COUNTS = 273, 278, 279
IMMEDIATE_LOSSLESS_GENERIC = 39
MMR = 1


class CorpusError(Exception):
    pass


def draw_page(name, size, columns):
    """The page as a one-bit image, black 0."""
    pick = random.Random(name)
    font = ImageFont.truetype(FONT, size, layout_engine=ImageFont.Layout.BASIC)
    page = Image.new("L", (WIDTH, HEIGHT), 255)
    draw = ImageDraw.Draw(page)
    space, gap = draw.textlength(" ", font=font), 60
    column_width = (WIDTH - 2 * MARGIN - gap * (columns - 1)) / columns
    for column in range(columns):
        left = MARGIN + column * (column_width + gap)
        y = MARGIN
        while y < HEIGHT - MARGIN - size:
            x, end = left, left + column_width * (1 if pick.random() < 0.85 else pick.uniform(0.3, 0.9))
            while True:
                word = pick.choice(WORDS)
                length = draw.textlength(word, font=font)
                if x + length > end:
                    break
                draw.text((x, y), word, 0, font=font)
                x += length + space
            y += round(size * 1.45)
    draw.rectangle((MARGIN, HEIGHT - MARGIN, WIDTH - MARGIN, HEIGHT - MARGIN + 4), fill=0)
    # A threshold moved by noise at every pixel leaves the uneven edges; a few dark pixels are the dust.
    noise = Image.frombytes("L", page.size, pick.randbytes(WIDTH * HEIGHT)).point(lambda v: 88 + v * 80 // 255)
    dust = Image.new("L", page.size, 0)
    for _ in range(400):
        dust.putpixel((pick.randrange(WIDTH), pick.randrange(HEIGHT)), 255)
    return ImageChops.subtract(ImageChops.subtract(page, noise), dust).point(lambda v: 255 if v else 0).convert("1", dither=0)


def bitmap(page):
    """The page as the reference decoders give it: 1 black, padding 0."""
    return reference.clear_padding(*page.size, page.point(lambda v: 0 if v else 255, "1").tobytes())


def encoded(page, options):
    with tempfile.TemporaryDirectory() as work:
        path = os.path.join(work, "page.pbm")
        with open(path, "wb") as f:
            f.write(reference.write_pbm(bitmap(page)))
        tool = os.path.join(jbig2_build.tool_dir(), "bin", "jbig2enc")
        result = subprocess.run([tool, *options, path], capture_output=True, timeout=120)
        if result.returncode or not result.stdout:
            raise CorpusError(f"jbig2enc exited {result.returncode}: {result.stderr[-300:]!r}")
        return result.stdout


def mmr(page):
    """The page as one MMR region: T.6 codes a 1 as black, which is how Pillow writes the bits of an inverted page."""
    width, height = page.size
    tags = TiffImagePlugin.ImageFileDirectory_v2()
    tags[ROWS_PER_STRIP] = height
    out = io.BytesIO()
    page.point(lambda v: 0 if v else 255, "1").save(out, "TIFF", compression="group4", tiffinfo=tags)
    with Image.open(io.BytesIO(out.getvalue())) as tiff:
        (offset,), (length,) = tiff.tag_v2[STRIP_OFFSETS], tiff.tag_v2[STRIP_BYTE_COUNTS]
    data = writer.region(width, height) + bytes([MMR]) + out.getvalue()[offset:offset + length]
    return reference.file_bytes([
        writer.page_information(0, width, height),
        reference.Segment(1, IMMEDIATE_LOSSLESS_GENERIC, 1, [], data),
        writer.end_of_page(2),
        writer.end_of_file(3),
    ], pages=1)


def decoded(data):
    return reference.with_pdfium(*reference.embedded(reference.parse(data), 1), WIDTH, HEIGHT)


def build(images):
    files = []
    for name, size, columns in PAGES:
        page = draw_page(name, size, columns)
        source = bitmap(page)
        for kind, data in (("generic", encoded(page, ())), ("symbol", encoded(page, ("-s",))), ("mmr", mmr(page))):
            result = decoded(data)
            if result is None or result[:2] != (WIDTH, HEIGHT) or kind != "symbol" and result != source:
                raise CorpusError(f"PDFium does not decode {name}-{kind}.jb2 to the drawn page")
            file = f"{name}-{kind}.jb2"
            with open(os.path.join(images, file), "wb") as f:
                f.write(data)
            files.append({"name": file, "kind": kind, "page": f"{size} px text in {columns} column(s)",
                          "size": len(data), "sha256": hashlib.sha256(data).hexdigest(),
                          "pageSha256": hashlib.sha256(result[2]).hexdigest()})
    return sorted(files, key=lambda file: file["name"])


def main(argv):
    parser = argparse.ArgumentParser(prog="jbig2_corpus.py", description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--out", default=os.path.join(ASSETS, "benchmark", "jbig2"))
    args = parser.parse_args(argv)
    try:
        jbig2_build.build(jbig2_build.load_pins())
        os.makedirs(args.out, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=args.out) as work:
            files = build(work)
            images = os.path.join(args.out, "images")
            shutil.rmtree(images, ignore_errors=True)
            os.makedirs(images)
            for file in files:
                shutil.copyfile(os.path.join(work, file["name"]), os.path.join(images, file["name"]))
    except (OSError, CorpusError, reference.StreamError, jbig2_build.BuildError, subprocess.SubprocessError) as e:
        print(f"jbig2_corpus.py: {e}", file=sys.stderr)
        return 1
    with open(os.path.join(args.out, "source.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump({
            "schemaVersion": 1,
            "origin": "pages drawn by tools/benchmarks/jbig2_corpus.py from its own words in Noto Serif",
            "licence": "the pages are this project's; Noto Serif is under the SIL Open Font License 1.1, which does not "
                       "reach a document made with it",
            "encoder": "generic and symbol: jbig2enc 0.32 with Leptonica 1.85.0 (-s for symbol); mmr: the Group 4 strip "
                       "of Pillow's libtiff in a segment jbig2_corpus.py writes",
            "pageSha256": "the page's rows as conformance/jbig2/cases.json hashes them, as PDFium decodes it",
            "files": files,
        }, f, indent=2)
        f.write("\n")
    print(f"{len(files)} files, {sum(file['size'] for file in files)} bytes in {args.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
