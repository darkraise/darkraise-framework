#!/usr/bin/env python3
"""Writes the JBIG2 conformance corpora.

    jbig2_generate.py --out DIR                  the commit corpus, conformance/jbig2
    jbig2_generate.py --full --out DIR           the nightly corpus, conformance/jbig2-full (its cases/ stay out of git)
    jbig2_generate.py --full --materialize DIR   the nightly corpus's cases/ alone, fetched by their pins

The commit corpus holds SerenityOS's JBIG2 test files (every coding procedure, each file the same 399x400 bitmap, and
T.88's Annex H stream), pages jbig2enc writes from a page drawn here, files of jbig2_writer.py for the geometry the
suite leaves out, and files a decoder refuses. The nightly corpus is the scanned pages of the UBC suite and of Apache
PDFBox, which state no licence and are never committed.

A cases.json row lists each page's size and the SHA-256 of its rows: (width + 7) / 8 bytes each, the first pixel in the
highest bit, 1 black, the bits past the width 0. "witnesses" names what the page was checked against: "source" is the
bitmap the file was made from, "pdfium" and "jbig2dec" the pinned decoders (jbig2_build.py), "poppler" the host's
pdfimages. PDFium must reproduce every page and another witness must agree with it, except where PDFium departs from
T.88: such a row says so in its note, its page is the source bitmap, and poppler must reproduce it. A row with "refuse" gives the failure a decoder owes instead:
"malformed", "unsupported" or "limit" (at the default DecodeLimits). A row with "globals" is one page as a PDF holds it:
"file" is the page's stream and "globals" the shared one, or null, both without a file header."""

import argparse
import hashlib
import json
import os
import random
import struct
import subprocess
import sys
import tempfile
import zipfile
from concurrent.futures import ThreadPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import generate  # noqa: E402
import jbig2_build  # noqa: E402
import jbig2_reference as reference  # noqa: E402
import jbig2_writer as writer  # noqa: E402
from hevc_generate import render_json  # noqa: E402
from jbig2_reference import Segment  # noqa: E402

FETCH_WORKERS = 8
SERENITY_NOT_THE_BITMAP = ("annex-h.jbig2",)

# A 5x7 face, one byte per row, for the page jbig2enc codes.
FACE = {
    "A": "0e11111f111111", "B": "1e11111e11111e", "C": "0e11101010110e", "D": "1e11111111111e", "E": "1f10101e10101f",
    "F": "1f10101e101010", "G": "0e11101713110f", "H": "1111111f111111", "I": "0e04040404040e", "K": "11121418141211",
    "L": "1010101010101f", "M": "111b1515111111", "N": "11191915131311", "O": "0e11111111110e", "P": "1e11111e101010",
    "R": "1e11111e141211", "S": "0f10100e01011e", "T": "1f040404040404", "U": "1111111111110e", "V": "11111111110a04",
    "W": "11111115151b11", "X": "11110a040a1111", "Y": "11110a04040404", "Z": "1f01020408101f", ".": "00000000000c0c",
    "2": "0e11010204081f", "8": "0e11110e11110e", " ": "00000000000000",
}
TEXT = ("THE SYMBOL CODER FINDS EVERY LETTER", "OF THIS PAGE MANY TIMES AND STORES",
        "EACH SHAPE ONCE.  T.88 CALLS THEM", "SYMBOLS AND PUTS THEM BACK BY PLACE",
        "WHICH IS WHAT A SCANNED PAGE NEEDS", "TO BECOME A SMALL FILE.")


class CorpusError(Exception):
    pass


# ------------------------------------------------------------------ inputs

def fetch_files(pin):
    """{name: bytes} of a pin's files, each fetched from the pinned commit and checked against its own hash."""
    def one(item):
        name, sha256 = item
        return name, generate.fetch({"url": f"{pin['url']}{pin['root']}/{name}", "sha256": sha256})

    with ThreadPoolExecutor(FETCH_WORKERS) as pool:
        paths = dict(pool.map(one, sorted(pin["files"].items())))
    contents = {}
    for name, path in paths.items():
        with open(path, "rb") as f:
            contents[name] = f.read()
    return contents


def ubc_files(pin):
    contents = {}
    with zipfile.ZipFile(generate.fetch(pin)) as bundle:
        for member in bundle.namelist():
            name = os.path.basename(member)
            if name in pin["files"]:
                contents[name] = bundle.read(member)
                got = hashlib.sha256(contents[name]).hexdigest()
                if got != pin["files"][name]:
                    raise CorpusError(f"{pin['url']}: {name} has sha256 {got}")
    missing = sorted(set(pin["files"]) - set(contents))
    if missing:
        raise CorpusError(f"{pin['url']} lacks {', '.join(missing)}")
    return contents


def text_page(first, width=1200, height=560, scale=4):
    """A page of text in FACE, its lines beginning at line first, a rule under it and a speckle on every 997th pixel."""
    page = [[0] * width for _ in range(height)]
    for n in range(len(TEXT)):
        for column, letter in enumerate(TEXT[(first + n) % len(TEXT)]):
            glyph = bytes.fromhex(FACE.get(letter, FACE["O"]))
            for y in range(7 * scale):
                for x in range(5 * scale):
                    if glyph[y // scale] >> (4 - x // scale) & 1:
                        page[40 + n * 80 + y][40 + column * 32 + x] = 1
    for x in range(40, width - 40):
        page[height - 30][x] = page[height - 29][x] = 1
    for place in range(0, width * height, 997):
        page[place // width][place % width] ^= 1
    return page


# ------------------------------------------------------------------ cases

class Corpus:
    def __init__(self):
        self.files, self.rows = {}, []

    def refuse(self, name, kind, data, note):
        self.add(f"{name}.jb2", data)
        self.rows.append({"id": name, "file": f"cases/{name}.jb2", "refuse": kind, "note": note})

    def add(self, name, data):
        if name in self.files:
            raise CorpusError(f"two cases named {name}")
        self.files[name] = data

    def decode_against_pdfium(self, name, data, source, note):
        """A file of one page that PDFium decodes wrongly: poppler and the source stand for it."""
        segments = reference.parse(data)
        streams, size = reference.embedded(segments, 1), reference.page_size(segments, 1)
        if reference.with_pdfium(*streams, *size) == source:
            raise CorpusError(f"{name}: PDFium decodes the page, so the row needs no exception")
        if reference.with_poppler(*streams, *size) != source:
            raise CorpusError(f"{name}: poppler's pdfimages is missing or does not give the source bitmap")
        self.add(f"{name}.jb2", data)
        self.rows.append({"id": name, "file": f"cases/{name}.jb2",
                          "pages": [{"width": source[0], "height": source[1],
                                     "sha256": hashlib.sha256(source[2]).hexdigest()}],
                          "witnesses": ["poppler", "source"], "note": note})

    @staticmethod
    def witness(name, streams, size, source):
        """PDFium's page, which must be the source where one is given, and the names of those that agree on it."""
        expected = reference.with_pdfium(*streams, *size)
        if expected is None:
            raise CorpusError(f"{name}: PDFium gives no page")
        if source and source != expected:
            raise CorpusError(f"{name}: PDFium's page is not the bitmap it was made from")
        agree = {"pdfium"} | ({"source"} if source else set())
        if reference.with_jbig2dec(*streams, *size) == expected:
            agree.add("jbig2dec")
        return expected, agree

    def decode(self, name, data, sources=None, note=None):
        """A file every page of which PDFium decodes to its source where one is given, and otherwise as jbig2dec does.
        sources is {page number: bitmap}."""
        segments = reference.parse(data)
        pages, witnesses = [], None
        for page in reference.page_numbers(segments):
            expected, agree = self.witness(f"{name} page {page}", reference.embedded(segments, page),
                                           reference.page_size(segments, page), (sources or {}).get(page))
            witnesses = agree if witnesses is None else witnesses & agree
            pages.append({"width": expected[0], "height": expected[1],
                          "sha256": hashlib.sha256(expected[2]).hexdigest()})
        if not pages or len(witnesses) < 2:
            raise CorpusError(f"{name}: {len(pages)} pages, only {witnesses} agree")
        self.add(f"{name}.jb2", data)
        row = {"id": name, "file": f"cases/{name}.jb2", "pages": pages, "witnesses": sorted(witnesses)}
        self.rows.append(row | ({"note": note} if note else {}))

    def embed(self, name, page):
        """The page of a decoded case as the streams of a PDF, under the case's own expected page."""
        row = next(r for r in self.rows if r["id"] == name)
        segments = reference.parse(self.files[f"{name}.jb2"])
        shared, body = reference.embedded(segments, page)
        case = f"embedded-{name}-{page}"
        self.add(f"{case}.page", body)
        if shared:
            self.add(f"{case}.globals", shared)
        self.rows.append({"id": case, "file": f"cases/{case}.page",
                          "globals": f"cases/{case}.globals" if shared else None,
                          "pages": [row["pages"][reference.page_numbers(segments).index(page)]],
                          "witnesses": row["witnesses"]})

    def decode_stream(self, name, segments, source, note):
        """One image of a PDF whose segments are written as they are, read by PDFium to its source."""
        stream = b"".join(s.header() + s.data for s in segments)
        page, witnesses = self.witness(name, (b"", stream), source[:2], source)
        case = f"embedded-{name}"
        self.add(f"{case}.page", stream)
        self.rows.append({"id": case, "file": f"cases/{case}.page", "globals": None,
                          "pages": [{"width": page[0], "height": page[1],
                                     "sha256": hashlib.sha256(page[2]).hexdigest()}],
                          "witnesses": sorted(witnesses), "note": note})


def add_serenity(corpus, pin):
    contents = fetch_files(pin)
    bitmap = reference.read_bmp(contents["json/bitmap.bmp"])
    for name, data in contents.items():
        if name.endswith(".jbig2"):
            corpus.decode("suite-" + name.removesuffix(".jbig2"), data,
                          None if name in SERENITY_NOT_THE_BITMAP else {1: bitmap})


def add_encoder(corpus):
    tool = os.path.join(jbig2_build.tool_dir(), "bin", "jbig2enc")
    pages = [writer.packed(text_page(n)) for n in (0, 2)]
    with tempfile.TemporaryDirectory() as work:
        names = []
        for n, page in enumerate(pages):
            names.append(os.path.join(work, f"{n}.pbm"))
            with open(names[-1], "wb") as f:
                f.write(reference.write_pbm(page))
        for name, options, inputs in (("generic", (), 1), ("generic-tpgd", ("-d",), 1), ("symbol", ("-s",), 1),
                                      ("symbol-pages", ("-s",), 2)):
            result = subprocess.run([tool, *options, *names[:inputs]], capture_output=True, timeout=120)
            if result.returncode or not result.stdout:
                raise CorpusError(f"jbig2enc {name} exited {result.returncode}: {result.stderr[-300:]!r}")
            # The symbol coder replaces a letter by a similar one, so its pages have no source bitmap.
            corpus.decode(f"jbig2enc-{name}", result.stdout,
                          None if "-s" in options else {n + 1: page for n, page in enumerate(pages[:inputs])})


def blob(random_, width, height):
    """A bitmap of blots: a pixel is likely black beside black ones."""
    page = [[0] * width for _ in range(height)]
    for y in range(height):
        for x in range(width):
            around = writer.pixel(page, x - 1, y) + writer.pixel(page, x, y - 1) + writer.pixel(page, x + 1, y - 1)
            page[y][x] = int(random_.random() < (0.08, 0.4, 0.7, 0.95)[around])
    return page


def combine(page, bitmap, x, y, operator):
    """6.2.5's combination of a bitmap onto the page, clipped to it."""
    for j, row in enumerate(bitmap):
        for i, bit in enumerate(row):
            if 0 <= x + i < len(page[0]) and 0 <= y + j < len(page):
                old = page[y + j][x + i]
                page[y + j][x + i] = (old | bit, old & bit, old ^ bit, 1 - (old ^ bit), bit)[operator]


def grid_place(m, n, offset, vector):
    """6.6.5.2: the top left of row m, column n of a halftone grid."""
    return (offset[0] + m * vector[1] + n * vector[0]) >> 8, (offset[1] + m * vector[0] - n * vector[1]) >> 8


def add_written(corpus):
    random_ = random.Random(88)
    w = writer

    def file(*segments, pages=1, random_access=False):
        return reference.file_bytes([*segments], random_access, pages)

    for template in range(4):
        for width, height in ((1, 1), (7, 3), (8, 2), (9, 5), (33, 6), (70, 40)):
            for typical in (False, True):
                page = blob(random_, width, height)
                corpus.decode(f"generic-t{template}-{width}x{height}" + ("-tpgd" if typical else ""),
                              file(w.page_information(0, width, height),
                                   w.generic_region(1, page, template, typical=typical), w.end_of_page(2),
                                   w.end_of_file(3)), {1: w.packed(page)})
        places = {"far": [(-9, 0), (-128, -1), (127, -3), (5, -128)], "row": [(-20, 0), (-2, 0), (-31, 0), (-40, -1)],
                  "same": [(-127, -2), (4, -2), (0, -3), (-1, -1)]}
        for name, at in places.items():
            page = blob(random_, 150, 40)
            corpus.decode(f"generic-t{template}-at-{name}",
                          file(w.page_information(0, 150, 40), w.generic_region(
                              1, page, template, at=at[:4 if template == 0 else 1], typical=True)),
                          {1: w.packed(page)})

    for template in range(2):
        for width, height in ((1, 1), (8, 3), (9, 4), (33, 5), (70, 40)):
            for typical in (False, True):
                old = blob(random_, width, height)
                page = [[bit ^ (random_.random() < 0.04) for bit in row] for row in old]
                at = ((-1, -1), (-1, -1)) if template or width & 1 else ((-3, -1), (4, -2))
                corpus.decode(f"refine-t{template}-{width}x{height}" + ("-tpgr" if typical else ""),
                              file(w.page_information(0, width, height), w.generic_region(1, old, 0, kind=36),
                                   w.refinement_region(2, page, old, template, [1], at=at, typical=typical)),
                              {1: w.packed(page)})

    # Regions that leave the page on each side, on a white and a black page, with every operator.
    for operator in range(5):
        for black in (False, True):
            page = [[int(black)] * 45 for _ in range(37)]
            segments = [w.page_information(0, 45, 37, black=black)]
            for n, (x, y, width, height) in enumerate(((3, 2, 21, 17), (30, 5, 40, 20), (9, 25, 17, 30),
                                                       (1, 0, 44, 37))):
                part = blob(random_, width, height)
                combine(page, part, x, y, operator)
                segments.append(w.generic_region(n + 1, part, n % 4, x=x, y=y, operator=operator))
            corpus.decode(f"clip-op{operator}-" + ("black" if black else "white"), file(*segments), {1: w.packed(page)})

    for template in range(4):
        for name, (width, height, count) in {"4x4": (4, 4, 17), "5x3": (5, 3, 2), "13x7": (13, 7, 5)}.items():
            for skewed in (False, True):
                patterns = [[[int((x * 7 + y * 3) % count < k) for x in range(width)] for y in range(height)]
                            for k in range(count)]
                offset, vector = ((-900, 3000), (width * 256 - 77, 300)) if skewed else ((0, 0), (width * 256, 0))
                size, operator = (61, 43), (template + skewed) % 5
                values = [[random_.randrange(count) for _ in range(11)] for _ in range(9)]
                skip = [[int(x + width <= 0 or x >= size[0] or y + height <= 0 or y >= size[1])
                         for x, y in (grid_place(m, n, offset, vector) for n in range(11))] for m in range(9)]
                values = [[0 if s else v for v, s in zip(*pair)] for pair in zip(values, skip)]
                page = [[0] * size[0] for _ in range(size[1])]
                for m, row in enumerate(values):
                    for n, value in enumerate(row):
                        combine(page, patterns[value], *grid_place(m, n, offset, vector), operator)
                corpus.decode(f"halftone-t{template}-{name}" + ("-skew" if skewed else ""),
                              file(w.page_information(0, *size), w.pattern_dictionary(1, patterns, template),
                                   w.halftone_region(2, values, count, template, [1], size, offset, vector,
                                                     operator=operator, skip=skip if skewed else None)),
                              {1: w.packed(page)})

    # Pages of different sizes whose segments interleave, in both organisations; a dictionary of page 0 serves both.
    patterns = [[[int((x + y) % 4 < k) for x in range(4)] for y in range(4)] for k in range(5)]
    first, second = blob(random_, 40, 30), blob(random_, 23, 51)
    values = [[(m + n) % 5 for n in range(10)] for m in range(7)]
    grid = [[0] * 40 for _ in range(30)]
    for m, row in enumerate(values):
        for n, value in enumerate(row):
            combine(grid, patterns[value], n * 4, m * 4, w.OR)
    combine(first, [row[:] for row in grid], 0, 0, w.OR)
    base = [[0] * 40 for _ in range(30)]
    combine(base, first, 0, 0, w.OR)
    dictionary = w.pattern_dictionary(0, patterns, 1, page=0)
    halftone = w.halftone_region(5, values, 5, 1, [0], (40, 30), (0, 0), (1024, 0))
    segments = [dictionary, w.page_information(1, 40, 30), w.page_information(2, 23, 51, page=2),
                w.generic_region(3, first, 2), w.generic_region(4, second, 1, page=2), halftone, w.end_of_page(6, 2),
                w.end_of_page(7), w.end_of_file(8)]
    for random_access in (False, True):
        corpus.decode("pages-interleaved" + ("-random" if random_access else ""),
                      file(*segments, pages=2, random_access=random_access),
                      {1: w.packed(first), 2: w.packed(second)})
    corpus.decode("pages-count-unknown", file(*segments, pages=None), {1: w.packed(first), 2: w.packed(second)})

    # A page of unknown height whose last stripe ends below its last region: the end of stripe gives the height.
    part = blob(random_, 31, 9)
    page = [[0] * 31 for _ in range(32)]
    combine(page, part, 0, 20, w.OR)
    corpus.decode("stripes-height-unknown",
                  file(w.page_information(0, 31, reference.UNKNOWN, stripe=16),
                       Segment(1, reference.END_OF_STRIPE, 1, [], struct.pack(">I", 15)),
                       w.generic_region(2, part, 0, y=20),
                       Segment(3, reference.END_OF_STRIPE, 1, [], struct.pack(">I", 31)), w.end_of_page(4)),
                  {1: w.packed(page)})
    comment = Segment(1, 62, 1, [], bytes.fromhex("20000000") + b"key\0value\0\0")
    corpus.decode("extension-comment", file(w.page_information(0, 31, 9), comment, w.generic_region(2, part, 3)),
                  {1: w.packed(part)})

    # A symbol refined to another size. T.88's Table 12 halves the growth [RDW, RDH] rounding down; PDFium's Huffman path
    # takes a quarter, which is the same for growths of -2 to 1 only.
    symbol, wrong = blob(random_, 21, 9), "PDFium takes a quarter of the growth, not the half of T.88's Table 12"
    for template, (wider, taller), refine in ((0, (0, 0), (0, 0)), (1, (1, -2), (0, 0)), (0, (-1, 1), (2, -1)),
                                              (1, (2, 0), (0, 0)), (0, (0, 3), (0, 0)), (1, (-3, 2), (0, 0)),
                                              (0, (4, -3), (0, 0)), (1, (3, 4), (-2, 1))):
        moved = (wider // 2 + refine[0], taller // 2 + refine[1])
        grown = [[w.pixel(symbol, x - moved[0], y - moved[1]) ^ (random_.random() < 0.04) for x in range(21 + wider)]
                 for y in range(9 + taller)]
        page = [[0] * 40 for _ in range(20)]
        combine(page, grown, 5, 0, w.OR)
        name = f"text-huffman-refine-t{template}-{wider}x{taller}" + ("-moved" if any(refine) else "")
        data = file(w.page_information(0, 40, 20), w.huffman_symbol(1, symbol),
                    w.huffman_refined_text(2, grown, symbol, template, [1], (40, 20), 5, refine))
        if wider // 2 == wider // 4 and taller // 2 == taller // 4:
            corpus.decode(name, data, {1: w.packed(page)})
        else:
            corpus.decode_against_pdfium(name, data, w.packed(page), wrong)

    # A region uses its own operator although the page's flags say that every one uses the default: 7.4.8.5 forbids such
    # a file and every decoder reads it so. A generator of its own leaves the rows above as they are.
    random_ = random.Random(89)
    for operator in range(5):
        page = [[0] * 40 for _ in range(30)]
        segments = [w.page_information(0, 40, 30, operator=w.XOR if operator == w.OR else w.OR, override=False)]
        for n, (x, y, used) in enumerate(((2, 3, w.OR), (9, 6, operator))):
            part = blob(random_, 27, 21)
            combine(page, part, x, y, used)
            segments.append(w.generic_region(n + 1, part, 0, x=x, y=y, operator=used))
        corpus.decode(f"operator{operator}-not-overridden", file(*segments), {1: w.packed(page)})


def symbol_dictionary(new, exported, code):
    """An arithmetic dictionary segment of template 0 whose data code(encoder) writes."""
    encoder = writer.ArithmeticEncoder()
    code(encoder)
    return Segment(1, 0, 1, [], bytes(2) + writer.at_bytes(writer.TEMPLATES[0][1]) + struct.pack(">II", exported, new)
                   + encoder.finish())


def empty_classes(encoder):
    for _ in range(3000):
        writer.integer(encoder, "height", 0)
        writer.integer(encoder, "width", None)


def empty_symbols(encoder, count, runs):
    writer.integer(encoder, "height", 1)
    for _ in range(count):
        writer.integer(encoder, "width", 0)
    writer.integer(encoder, "width", None)
    for run in runs:
        writer.integer(encoder, "export", run)


def add_refusals(corpus):
    w = writer
    part = blob(random.Random(8), 20, 10)
    page, region = w.page_information(0, 20, 10), w.generic_region(1, part, 0)
    pattern = w.pattern_dictionary(1, [[[0] * 4] * 4, [[1] * 4] * 4], 0)

    def file(*segments):
        return reference.file_bytes([*segments], False, 1)

    def patched(segment, offset, value):
        data = bytearray(segment.data)
        data[offset:offset + len(value)] = value
        return Segment(segment.number, segment.type, segment.page, segment.refs, bytes(data))

    whole = file(page, region)
    big = struct.pack(">I", 60000)
    for name, kind, data, note in (
            ("cut-file-header", "malformed", whole[:11], "the file ends inside its header"),
            ("cut-segment-header", "malformed", file(page)[:-19 - 6], "the file ends inside a segment header"),
            ("cut-segment-data", "malformed", whole[:-9], "a segment's data ends past the file"),
            ("no-page", "malformed", file(region), "a region of a page no page information opens"),
            ("page-width-zero", "malformed", file(patched(page, 0, bytes(4))), "a page 0 pixels wide"),
            ("page-height-unknown-unstriped", "malformed", file(patched(page, 4, b"\xff" * 4), region),
             "an unknown height on a page that is not striped (7.4.8.2)"),
            ("page-too-large", "limit", file(patched(page, 0, big * 2), region), "3,600,000,000 pixels"),
            ("region-too-large", "limit", file(page, patched(region, 0, big * 2)), "3,600,000,000 pixels"),
            ("region-operator", "malformed", file(page, patched(region, 16, b"\x05")), "combination operator 5"),
            ("generic-extended-template", "unsupported", file(page, patched(region, 17, b"\x10")),
             "the twelve adaptive pixels of T.88 Amendment 2"),
            ("generic-at-ahead", "malformed", file(page, patched(region, 18, b"\x00\x00")),
             "an adaptive pixel at the coded pixel itself"),
            ("generic-at-below", "malformed", file(page, patched(region, 18, b"\xff\x01")),
             "an adaptive pixel in the next row"),
            ("reference-missing", "malformed", file(page, w.refinement_region(3, part, part, 0, [2])),
             "a refinement of segment 2, which the file lacks"),
            ("reference-forward", "malformed",
             file(page, w.refinement_region(1, part, part, 0, [2]), w.generic_region(2, part, 0, kind=36)),
             "a segment that refers to a later one (7.2.5)"),
            ("reference-wrong-kind", "malformed", file(page, pattern, w.refinement_region(2, part, part, 0, [1])),
             "a refinement of a pattern dictionary"),
            ("reference-wrong-size", "malformed",
             file(page, w.generic_region(1, [row[:8] for row in part], 0, kind=36),
                  w.refinement_region(2, part, part, 0, [1])), "a refinement of a narrower bitmap (7.4.7.5)"),
            ("halftone-no-patterns", "malformed",
             file(page, w.halftone_region(1, [[0, 1]], 2, 0, [], (20, 10), (0, 0), (1024, 0))),
             "a halftone region without a pattern dictionary"),
            ("halftone-grid-too-large", "limit",
             file(page, pattern, patched(w.halftone_region(2, [[0, 1]], 2, 0, [1], (20, 10), (0, 0), (1024, 0)), 18,
                                         big * 2)), "a grid of 3,600,000,000 cells"),
            ("patterns-too-many", "limit", file(page, patched(pattern, 3, b"\xff\xff\xff\xfe")),
             "4,294,967,295 patterns"),
            ("pattern-width-zero", "malformed", file(page, patched(pattern, 1, b"\x00")), "patterns 0 pixels wide"),
            ("symbols-too-many", "limit",
             file(page, Segment(1, 0, 1, [], bytes.fromhex("0000 03ff fdff 02fe fefe 7fffffff 7fffffff") + bytes(8))),
             "2,147,483,647 new symbols"),
            ("symbols-exported-too-many", "malformed",
             file(page, Segment(1, 0, 1, [], bytes.fromhex("0000 03ff fdff 02fe fefe 00000002 00000001") + bytes(8))),
             "two exported symbols of one"),
            ("symbols-empty-classes", "limit", file(page, symbol_dictionary(1, 1, empty_classes)),
             "height classes without a symbol, which the coder goes on giving after the data's end"),
            ("symbols-empty-export-runs", "limit",
             file(page, symbol_dictionary(1, 1, lambda encoder: empty_symbols(encoder, 1, [0] * 3000))),
             "export runs of no symbols, which the coder goes on giving after the data's end"),
            ("symbols-referred-too-often", "limit",
             file(page, symbol_dictionary(8192, 8192, lambda encoder: empty_symbols(encoder, 8192, (0, 8192))),
                  Segment(2, 6, 1, [1] * 5000, w.region(20, 10) + bytes(6))),
             "a dictionary of 8,192 symbols referred to 5,000 times"),
            ("text-no-symbols", "malformed",
             file(page, Segment(1, 6, 1, [], w.region(20, 10) + bytes.fromhex("0000 00000001") + bytes(8))),
             "an instance of a symbol where no dictionary gives one"),
            ("extension-necessary", "unsupported",
             file(page, Segment(1, 62, 1, [], bytes.fromhex("a0000001 00")), region),
             "an unknown extension marked necessary (7.4.14.1)"),
            ("colour-palette", "unsupported", file(page, Segment(1, 54, 1, [], bytes(8)), region),
             "the colour palette of T.88 Amendment 3"),
            ("type-reserved", "unsupported", file(page, Segment(1, 33, 1, [], bytes(8)), region),
             "a segment type T.88 does not define")):
        corpus.refuse(f"refuse-{name}", kind, data, note)


def add_embedded(corpus):
    w = writer
    for name, page in (("suite-bitmap", 1), ("suite-bitmap-initially-unknown-size", 1), ("suite-annex-h", 2),
                       ("suite-bitmap-symbol-global", 1), ("suite-bitmap-halftone-global", 1), ("suite-bitmap-mmr", 1),
                       ("suite-bitmap-stripe-initially-unknown-height", 1), ("jbig2enc-symbol-pages", 2),
                       ("pages-interleaved", 2), ("stripes-height-unknown", 1)):
        corpus.embed(name, page)

    random_ = random.Random(97)
    note = "a segment names another page than its image's; PDFium, jbig2dec and poppler look at no page here"
    bitmap, old, new = blob(random_, 40, 30), blob(random_, 16, 8), blob(random_, 16, 8)
    page = w.page_information(0, 40, 30)
    for number in (2, 0):
        corpus.decode_stream(f"region-of-page-{number}", [page, w.generic_region(1, bitmap, 0, page=number)],
                             w.packed(bitmap), note)
    drawn = [[0] * 40 for _ in range(30)]
    combine(drawn, new, 4, 0, w.OR)
    corpus.decode_stream("dictionary-of-page-2", [page, w.huffman_symbol(1, old, page=2),
                                                  w.huffman_refined_text(2, new, old, 0, [1], (40, 30), 4)],
                         w.packed(drawn), note)


def tool_versions(pins, names):
    return {name: {key: pins[name][key] for key in ("version", "commit", "url", "sha256", "origin", "licence")
                   if key in pins[name]} for name in names}


def commit_corpus(pins):
    corpus = Corpus()
    add_serenity(corpus, pins["serenity"])
    add_encoder(corpus)
    add_written(corpus)
    add_embedded(corpus)
    add_refusals(corpus)
    source = {
        "set": "commit", "generator": "tools/conformance/jbig2_generate.py",
        "build": "tools/conformance/jbig2_build.py", "pins": "tools/conformance/jbig2_tools.json",
        "oracle": "each file's own source bitmap where it has one, PDFium, and jbig2dec where it agrees; poppler for the "
                  "rows PDFium gets wrong",
        "tools": tool_versions(pins, ("pdfium", "jbig2dec", "jbig2enc", "leptonica", "serenity")),
        "licences": {"suite-*": pins["serenity"]["licence"] + "; THIRD-PARTY-NOTICES.md",
                     "the others": "written by the generator"},
        "note": "jbig2dec 0.20 decodes most refinement and some AND, XNOR and custom adaptive pixel cases wrongly; "
                "those rows rest on their source bitmap and PDFium. PDFium places a refined symbol wrongly in Huffman "
                "text regions; those rows rest on their source bitmap and poppler (pdfimages 25.03.0)",
    }
    return corpus, source


def full_files(pins):
    files = {f"ubc-{name.removesuffix('.jb2')}": data for name, data in ubc_files(pins["ubc"]).items()
             if name.endswith(".jb2")}
    return files | {f"pdfbox-{name.removesuffix('.jb2')}": data for name, data in fetch_files(pins["pdfbox"]).items()}


def full_corpus(pins):
    corpus = Corpus()
    ubc = ubc_files(pins["ubc"])
    bitmaps = {name: reference.read_bmp(ubc[f"{name}.bmp"]) for name in ("042", "amb")}
    for name, data in sorted(full_files(pins).items()):
        parts = name.split("-", 1)[1].split("_")
        source = bitmaps.get(parts[0]) if name.startswith("ubc-") and len(parts) == 2 else None
        corpus.decode(name, data, {1: source} if source else None)
    source = {
        "set": "nightly", "generator": "tools/conformance/jbig2_generate.py --full",
        "build": "tools/conformance/jbig2_build.py", "pins": "tools/conformance/jbig2_tools.json",
        "oracle": "the suite's own source bitmaps for 042 and amb, PDFium, and jbig2dec where it agrees",
        "tools": tool_versions(pins, ("pdfium", "jbig2dec", "pdfbox", "ubc")),
        "fetched": True,
        "excluded": pins["ubc"]["excluded"] + pins["pdfbox"]["excluded"],
        "note": "only source.json and cases.json are committed; generate.py jbig2-full --materialize fetches the files "
                "by their pins and checks each row's sha256",
    }
    return corpus, source


def write_files(root, files):
    os.makedirs(root, exist_ok=True)
    for name, data in files.items():
        with open(os.path.join(root, name), "wb") as f:
            f.write(data)


def materialize(target, files):
    with open(os.path.join(generate.DEFAULT_ROOT, "jbig2-full", "cases.json"), encoding="utf-8") as f:
        rows = json.load(f)["cases"]
    for row in rows:
        got = hashlib.sha256(files.get(row["id"], b"")).hexdigest()
        if got != row["fileSha256"]:
            raise CorpusError(f"{row['file']} has sha256 {got}, cases.json says {row['fileSha256']}")
    write_files(os.path.join(target, "cases"), {f"{row['id']}.jb2": files[row["id"]] for row in rows})
    print(f"::notice::materialized {len(rows)} files of jbig2-full into {target}")


def main(argv):
    parser = argparse.ArgumentParser(prog="jbig2_generate.py", description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--full", action="store_true")
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--out")
    mode.add_argument("--materialize")
    args = parser.parse_args(argv)
    pins = jbig2_build.load_pins()
    if args.materialize:
        if not args.full:
            raise CorpusError("only the nightly corpus is materialized: --full --materialize DIR")
        materialize(args.materialize, full_files(pins))
        return 0
    out = os.path.abspath(args.out)
    if os.path.lexists(out):
        raise CorpusError(f"out-dir exists: {out}")
    jbig2_build.build(pins)
    corpus, source = (full_corpus if args.full else commit_corpus)(pins)
    for row in corpus.rows:
        row["fileSha256"] = hashlib.sha256(corpus.files[os.path.basename(row["file"])]).hexdigest()
    os.makedirs(out)
    write_files(os.path.join(out, "cases"), corpus.files)
    source["cases"], source["bytes"] = len(corpus.rows), sum(map(len, corpus.files.values()))
    for name, value in (("source.json", source), ("cases.json", {"cases": corpus.rows})):
        with open(os.path.join(out, name), "w", encoding="utf-8", newline="\n") as f:
            f.write(render_json(value) + "\n")
    print(f"{source['cases']} cases, {source['bytes']} bytes")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv[1:]))
    except (CorpusError, reference.StreamError, jbig2_build.BuildError, generate.GenerateError, OSError) as error:
        print(f"::error::{error}", file=sys.stderr)
        sys.exit(1)
