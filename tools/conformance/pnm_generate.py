#!/usr/bin/env python3
"""Writes the pnm conformance inputs: deterministic PBM, PGM, PPM, PAM and PFM files built byte by byte, independent
of the C# encoder.

pnm_generate.py --out <dir> [--probes]

Writes <dir>/<id>.<extension> per case, <dir>/cases.json and <dir>/expected/. cases.json is a list sorted by id of
{"id", "extension", "groups", "pixelFormat", "warnings", "outcome": "decode" | "refuse"}: the generator's own truth, the
answer spec section 3 and the record of list N (simple_lists.json) expect of the decoder. A case belongs to every
group it exercises (the groups of SimpleCorpus). A PFM case also holds "width", "height", "channels" and "oracleCheck"
("pfmtopam": libnetpbm has no PFM reader, so generate.py checks the case with Netpbm's converter).

expected/<id>.pam holds the pixels of a decode case as a canonical rgba16 PAM: each sample v of maxval M scaled to
the delivered depth D (255 when M <= 255, else 65535) by (v * D + M / 2) / M, an 8-bit result widened by 257; gray is
(v, v, v) and a format without alpha is opaque. A PFM case has expected/<id>.f32 instead: its rows top-down as raw
little-endian floats. Every PFM sample is k / 255 for a whole k, which pfmtopam's default maxval of 255 reads back
exactly. Damaged cases are included (the recovery rule's samples: every pixel wholly in the file before the damage,
zeros after it; a token that is no number reads as zero and a sample above maxval as maxval). --probes writes only
the cases that isolate a row of list N.

libnetpbm refuses a plain PGM or PPM whose last number ends at the end of the file, so every plain file here ends
with a newline, except the one case that records that refusal.
"""

import argparse
import json
import os
import struct
import sys

from bmp_generate import write_cases

TRUNCATED, CORRUPT = "pnm.truncated", "pnm.corrupt-sample"
MAXVAL_GROUPS = (1, 15, 255, 1023, 65535)
FORMATS = {1: "Gray", 2: "GrayAlpha", 3: "Rgb", 4: "Rgba"}
EXTENSIONS = {1: "pbm", 2: "pgm", 3: "ppm", 4: "pbm", 5: "pgm", 6: "ppm", 7: "pam"}
TUPLE_TYPES = {1: "GRAYSCALE", 2: "GRAYSCALE_ALPHA", 3: "RGB", 4: "RGB_ALPHA"}


def full_of(maxval):
    return 255 if maxval <= 255 else 65535


def canonical(pixel, maxval):
    """A pixel's samples as the canonical 16-bit (r, g, b, a)."""
    full = full_of(maxval)
    wide = [(v * full + maxval // 2) // maxval * (257 if full == 255 else 1) for v in pixel]
    if len(wide) < 3:
        return (wide[0], wide[0], wide[0], wide[1] if len(wide) == 2 else 65535)
    return (*wide[:3], wide[3] if len(wide) == 4 else 65535)


def pam16_bytes(rows):
    header = f"P7\nWIDTH {len(rows[0])}\nHEIGHT {len(rows)}\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n"
    return header.encode("ascii") + b"".join(struct.pack(">4H", *pixel) for row in rows for pixel in row)


def pattern(width, height, depth, maxval):
    """Rows of sample tuples spread over 0..maxval, the first pixel all 0 and the last all maxval."""
    rows = [[tuple(((x * 7 + y * 13 + plane * 29 + x * y * 3 + 1) * 2654435761 >> 7) % (maxval + 1)
                   for plane in range(depth)) for x in range(width)] for y in range(height)]
    rows[0][0] = (0,) * depth
    rows[-1][-1] = (maxval,) * depth
    return rows


def raw_raster(rows, maxval):
    code = ">B" if maxval < 256 else ">H"
    return b"".join(struct.pack(code, v) for row in rows for pixel in row for v in pixel)


def plain_raster(rows, separator=" "):
    """One line of numbers per image row."""
    return "".join(separator.join(str(v) for pixel in row for v in pixel) + "\n" for row in rows).encode("ascii")


def bit_rows(rows):
    """PBM bits of gray rows at maxval 1: a 1 is black, the sample 0."""
    return [[1 - pixel[0] for pixel in row] for row in rows]


def packed_bits(bits, padding=0):
    """Rows of bits packed from the most significant bit, each row padded to a byte with the padding bit."""
    out = bytearray()
    for row in bits:
        row = row + [padding] * (-len(row) % 8)
        out += bytes(sum(bit << (7 - k) for k, bit in enumerate(row[at : at + 8])) for at in range(0, len(row), 8))
    return bytes(out)


def pnm_file(kind, rows, maxval=1, header=None, separator=" "):
    """A P1 to P6 file of sample rows; header replaces the usual one (magic, size, maxval and one newline)."""
    width, height = len(rows[0]), len(rows)
    if header is None:
        header = f"P{kind}\n{width} {height}\n" + ("" if kind in (1, 4) else f"{maxval}\n")
    if kind == 1:
        body = "".join(separator.join(str(bit) for bit in row) + "\n" for row in bit_rows(rows)).encode("ascii")
    elif kind == 4:
        body = packed_bits(bit_rows(rows))
    else:
        body = plain_raster(rows, separator) if kind < 4 else raw_raster(rows, maxval)
    return header.encode("ascii") + body


def pam_file(rows, maxval, tuple_type="", depth=None, header=None):
    depth = len(rows[0][0]) if depth is None else depth
    if header is None:
        header = (f"P7\nWIDTH {len(rows[0])}\nHEIGHT {len(rows)}\nDEPTH {depth}\nMAXVAL {maxval}\n"
                  + (f"TUPLTYPE {tuple_type}\n" if tuple_type else "") + "ENDHDR\n")
    return header.encode("ascii") + raw_raster(rows, maxval)


def case(case_id, kind, data, groups, rows=None, maxval=1, outcome="decode", warnings=(), kept=None, **more):
    """A case of a P<kind> file. rows are the sample tuples the decoder delivers before scaling; kept is the count of
    whole pixels before the damage, in file order, and the pixels after them are zero."""
    entry = {"id": case_id, "extension": EXTENSIONS[kind], "groups": sorted({"refuse" if outcome == "refuse" else
                                                                             f"p{kind}", *groups}),
             "pixelFormat": "Gray8", "warnings": list(warnings), "outcome": outcome, "data": data}
    if rows is not None:
        depth, width = len(rows[0][0]), len(rows[0])
        pixels = [pixel for row in rows for pixel in row]
        if kept is not None:
            pixels = pixels[:kept] + [(0,) * depth] * (len(pixels) - kept)
        wide = [canonical(pixel, maxval) for pixel in pixels]
        if kept is not None and depth in (2, 4):
            wide = wide[:kept] + [(0, 0, 0, 0)] * (len(wide) - kept)
        entry["pixelFormat"] = FORMATS[depth] + ("8" if maxval <= 255 else "16")
        entry["expected"] = pam16_bytes([wide[at : at + width] for at in range(0, len(wide), width)])
    entry.update(more)
    return entry


def maxval_group(maxval):
    return [f"maxval-{maxval}"] if maxval in MAXVAL_GROUPS else []


def bitmap_cases():
    cases = []
    rows = pattern(13, 5, 1, 1)
    one = [[(0,)]]
    # List N (a): a 1 is black, and plain digits need no whitespace between them.
    cases.append(case("p1", 1, pnm_file(1, rows), ["list-n-a"], rows))
    cases.append(case("p1-packed-digits", 1, pnm_file(1, rows, separator=""), ["list-n-a"], rows))
    cases.append(case("p1-no-final-newline", 1, b"P1\n3 1\n101", ["list-n-a"], [[(0,), (1,), (0,)]]))
    cases.append(case("p1-1x1", 1, pnm_file(1, one), ["list-n-a"], one))
    cases.append(case("p4", 4, pnm_file(4, rows), ["list-n-a"], rows))
    cases.append(case("p4-1x1", 4, pnm_file(4, one), ["list-n-a"], one))
    wide = pattern(16, 3, 1, 1)
    cases.append(case("p4-16x3", 4, pnm_file(4, wide), ["list-n-a"], wide))
    # The bits that pad a row to a byte are set and are no pixels.
    nine = [[(0,)] + [(1,)] * 7 + [(0,)]] * 2
    cases.append(case("p4-padding-bits", 4, b"P4\n9 2\n" + packed_bits(bit_rows(nine), padding=1), ["list-n-a"], nine))
    return cases


def graymap_cases():
    cases = []
    for kind in (2, 5):
        for depth in (1, 3):
            for maxval in MAXVAL_GROUPS:
                rows = pattern(5, 4, depth, maxval)
                cases.append(case(f"p{kind + (depth == 3)}-maxval-{maxval}", kind + (depth == 3),
                                  pnm_file(kind + (depth == 3), rows, maxval), [*maxval_group(maxval), "list-n-b"], rows,
                                  maxval))
    # List N (b): every sample of small maxvals, and the samples around the rounding point of larger ones.
    for maxval in (2, 3, 7, 31, 100, 254):
        rows = [[(v,) for v in range(maxval + 1)]]
        cases.append(case(f"p5-scale-{maxval}", 5, pnm_file(5, rows, maxval), ["list-n-b"], rows, maxval))
    for maxval in (256, 300, 1000, 4095, 65534):
        samples = sorted({0, 1, 2, maxval // 3, maxval // 2 - 1, maxval // 2, maxval // 2 + 1, maxval - 2, maxval - 1,
                          maxval})
        rows = [[(v,) for v in samples]]
        cases.append(case(f"p5-scale-{maxval}", 5, pnm_file(5, rows, maxval), ["list-n-b"], rows, maxval))
        rows = [[(v, maxval - v, v // 2) for v in samples]]
        cases.append(case(f"p3-scale-{maxval}", 3, pnm_file(3, rows, maxval), ["list-n-b"], rows, maxval))
    one = [[(200, 100, 50)]]
    cases.append(case("p6-1x1", 6, pnm_file(6, one, 255), maxval_group(255), one, 255))
    cases.append(case("p2-1x1", 2, pnm_file(2, [[(7,)]], 15), maxval_group(15), [[(7,)]], 15))
    # Comments and every kind of whitespace in a header; many numbers on a line, and one per line.
    rows = pattern(3, 2, 3, 255)
    cases.append(case("p6-header-comments", 6,
                      pnm_file(6, rows, 255, "P6\n# a comment\n# another\n3\t2\r\n255\n"), maxval_group(255), rows, 255))
    cases.append(case("p5-header-one-line", 5, pnm_file(5, pattern(4, 3, 1, 255), 255, "P5 4 3 255\n"),
                      maxval_group(255), pattern(4, 3, 1, 255), 255))
    cases.append(case("p2-header-comment-after-size", 2,
                      pnm_file(2, pattern(4, 2, 1, 15), 15, "P2 # the size follows\n4 2 # and the maxval\n15\n"),
                      maxval_group(15), pattern(4, 2, 1, 15), 15))
    rows = pattern(4, 3, 3, 255)
    cases.append(case("p3-one-number-per-line", 3, pnm_file(3, rows, 255, separator="\n"), maxval_group(255), rows, 255))
    cases.append(case("p3-tabs-and-carriage-returns", 3, pnm_file(3, rows, 255, separator="\t\r\n "), maxval_group(255),
                      rows, 255))
    # A plain file whose last number ends at the end of the file is whole.
    cases.append(case("p2-no-final-newline", 2, b"P2\n2 1\n15\n0 15", maxval_group(15), [[(0,), (15,)]], 15))
    return cases


def pam_cases():
    cases = []
    for depth in (1, 2, 3, 4):
        for maxval in (255, 65535):
            rows = pattern(5, 3, depth, maxval)
            cases.append(case(f"p7-d{depth}-maxval-{maxval}", 7, pam_file(rows, maxval, TUPLE_TYPES[depth]),
                              [f"pam-d{depth}", *maxval_group(maxval), "list-n-c"], rows, maxval))
    for depth, maxval in ((1, 15), (2, 1023), (3, 15), (4, 1023), (2, 1), (4, 100)):
        rows = pattern(4, 3, depth, maxval)
        cases.append(case(f"p7-d{depth}-maxval-{maxval}", 7, pam_file(rows, maxval, TUPLE_TYPES[depth]),
                          [f"pam-d{depth}", *maxval_group(maxval), "list-n-b", "list-n-c"], rows, maxval))
    # List N (c): the depth decides the format, whatever TUPLTYPE says.
    rows = pattern(6, 2, 1, 1)
    cases.append(case("p7-blackandwhite", 7, pam_file(rows, 1, "BLACKANDWHITE"), ["pam-d1", "maxval-1", "list-n-c"], rows, 1))
    rows = pattern(4, 2, 2, 1)
    cases.append(case("p7-blackandwhite-alpha", 7, pam_file(rows, 1, "BLACKANDWHITE_ALPHA"),
                      ["pam-d2", "maxval-1", "list-n-c"], rows, 1))
    rows = pattern(3, 2, 3, 255)
    named = ["pam-d3", "maxval-255", "list-n-c"]
    cases.append(case("p7-d3-named-grayscale", 7, pam_file(rows, 255, "GRAYSCALE"), named, rows, 255))
    cases.append(case("p7-d3-no-tuple-type", 7, pam_file(rows, 255), named, rows, 255))
    cases.append(case("p7-d3-unknown-tuple-type", 7, pam_file(rows, 255, "CMY"), named, rows, 255))
    gray_alpha = pattern(3, 2, 2, 255)
    cases.append(case("p7-d2-named-grayscale", 7, pam_file(gray_alpha, 255, "GRAYSCALE"),
                      ["pam-d2", "maxval-255", "list-n-c"], gray_alpha, 255))
    gray = pattern(3, 2, 1, 255)
    cases.append(case("p7-d1-named-rgb", 7, pam_file(gray, 255, "RGB"), ["pam-d1", "maxval-255", "list-n-c"], gray, 255))
    # Header lines in another order, with comments and a blank line.
    header = "P7\n# written by hand\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\n\nHEIGHT 2\nDEPTH 4\nWIDTH 3\n# the end\nENDHDR\n"
    rows = pattern(3, 2, 4, 255)
    cases.append(case("p7-header-reordered", 7, pam_file(rows, 255, header=header), ["pam-d4", "maxval-255"], rows, 255))
    one = [[(1, 2, 3, 4)]]
    cases.append(case("p7-1x1", 7, pam_file(one, 255, "RGB_ALPHA"), ["pam-d4", "maxval-255"], one, 255))
    return cases


def float_bytes(rows, code):
    return b"".join(struct.pack(code, k / 255) for row in rows for pixel in row for k in pixel)


def float_case(case_id, colour, rows, scale, groups=(), outcome="decode", warnings=(), cut=None, kept_rows=None):
    """A PFM case of rows (top-down tuples of whole numbers k, each sample k / 255). A negative scale stores
    little-endian floats; the file holds the rows bottom-up. cut keeps that many bytes of the rows, and kept_rows is
    how many of the bottom rows are then whole."""
    width, height, channels = len(rows[0]), len(rows), 3 if colour else 1
    body = float_bytes(rows[::-1], "<f" if scale.startswith("-") else ">f")
    data = f"P{'F' if colour else 'f'}\n{width} {height}\n{scale}\n".encode("ascii") + (body if cut is None else body[:cut])
    entry = {"id": case_id, "extension": "pfm",
             "groups": sorted({"refuse", *groups} if outcome == "refuse" else {"pf-color" if colour else "pf-gray", *groups}),
             "pixelFormat": "RgbFloat32" if colour else "GrayFloat32", "warnings": list(warnings), "outcome": outcome,
             "data": data, "width": width, "height": height, "channels": channels, "oracleCheck": "pfmtopam"}
    if outcome == "decode":
        if kept_rows is not None:
            rows = [[(0,) * channels] * width] * (height - kept_rows) + rows[height - kept_rows :]
        entry["expected"] = {f"{case_id}.f32": float_bytes(rows, "<f")}
    return entry


def float_cases():
    """List N (d): the rows are stored bottom-up, the scale's sign gives the byte order and the samples are
    delivered as stored."""
    colour = pattern(4, 3, 3, 255)
    gray = pattern(5, 3, 1, 255)
    groups = ["list-n-d"]
    return [
        float_case("pf-color-little", True, colour, "-1.0", groups),
        float_case("pf-color-big", True, colour, "1.0", groups),
        float_case("pf-gray-little", False, gray, "-1.0", groups),
        float_case("pf-gray-big", False, gray, "1.0", groups),
        float_case("pf-color-1x1", True, [[(255, 0, 128)]], "-1.0", groups),
        float_case("pf-gray-1x1", False, [[(51,)]], "1.0", groups),
        float_case("pf-gray-1x4", False, [[(k,)] for k in (0, 85, 170, 255)], "-1.0", groups),
        # The scale's magnitude does not multiply the samples.
        float_case("pf-color-scale-2", True, colour, "-2.0", groups),
        float_case("pf-gray-scale-half", False, gray, "0.5", groups),
    ]


def trailing_cases():
    """List N (e): data after the first image is ignored."""
    cases = []
    groups = ["list-n-e"]
    rows = pattern(2, 2, 3, 255)
    second = pnm_file(6, pattern(3, 1, 3, 255), 255)
    cases.append(case("p6-two-images", 6, pnm_file(6, rows, 255) + second, [*groups, "maxval-255"], rows, 255))
    gray = pattern(3, 2, 1, 15)
    cases.append(case("p2-two-images", 2, pnm_file(2, gray, 15) + pnm_file(2, gray[::-1], 15), [*groups, "maxval-15"],
                      gray, 15))
    bits = pattern(9, 2, 1, 1)
    cases.append(case("p4-trailing-bytes", 4, pnm_file(4, bits) + b"\xff\x00trailing", groups, bits))
    cases.append(case("p1-two-images", 1, pnm_file(1, bits) + pnm_file(1, bits[::-1]), groups, bits))
    pam = pattern(2, 2, 4, 255)
    cases.append(case("p7-two-images", 7, pam_file(pam, 255, "RGB_ALPHA") * 2, [*groups, "pam-d4", "maxval-255"], pam, 255))
    one = [[(64, 128, 255)]]
    cases.append(float_case("pf-two-images", True, one, "-1.0", groups))
    cases[-1]["data"] += cases[-1]["data"]
    return cases


def damaged_cases():
    cases = []
    truncated, corrupt = ["warn-truncated"], ["warn-corrupt-sample"]
    rows = pattern(2, 2, 3, 255)
    whole = pnm_file(6, rows, 255)
    cases.append(case("warn-truncated-raw-p6", 6, whole[:-6], [*truncated, "maxval-255"], rows, 255,
                      warnings=[TRUNCATED], kept=2))
    cases.append(case("warn-truncated-raw-p6-in-pixel", 6, whole[:-4], [*truncated, "maxval-255"], rows, 255,
                      warnings=[TRUNCATED], kept=2))
    wide = pattern(3, 2, 1, 1023)
    cases.append(case("warn-truncated-raw-p5-in-sample", 5, pnm_file(5, wide, 1023)[:-3], [*truncated, "maxval-1023"],
                      wide, 1023, warnings=[TRUNCATED], kept=4))
    bits = pattern(10, 3, 1, 1)
    cases.append(case("warn-truncated-raw-p4", 4, pnm_file(4, bits)[:-2], truncated, bits, warnings=[TRUNCATED], kept=20))
    pam = pattern(3, 2, 4, 255)
    cases.append(case("warn-truncated-p7", 7, pam_file(pam, 255, "RGB_ALPHA")[:-9], [*truncated, "pam-d4", "maxval-255"],
                      pam, 255, warnings=[TRUNCATED], kept=3))
    gray = [[(10,), (20,)], [(30,), (40,)]]
    cases.append(case("warn-truncated-plain-p2", 2, b"P2\n2 2\n255\n10 20\n", [*truncated, "maxval-255"], gray, 255,
                      warnings=[TRUNCATED], kept=2))
    cases.append(case("warn-truncated-plain-p1", 1, b"P1\n3 2\n101\n1\n", truncated,
                      [[(0,), (1,), (0,)], [(0,), (0,), (0,)]], warnings=[TRUNCATED], kept=4))
    cases.append(case("warn-truncated-no-raster", 5, b"P5\n2 2\n255\n", [*truncated, "maxval-255"],
                      [[(0,), (0,)], [(0,), (0,)]], 255, warnings=[TRUNCATED], kept=0))
    # A Pf of two rows cut after the row stored first, the bottom one.
    cases.append(float_case("warn-truncated-pf", False, [[(51,), (102,)], [(153,), (204,)]], "-1.0", truncated,
                            warnings=[TRUNCATED], cut=8, kept_rows=1))
    cases.append(float_case("warn-truncated-pf-in-row", True, pattern(2, 3, 3, 255), "1.0", truncated,
                            warnings=[TRUNCATED], cut=24 + 10, kept_rows=1))
    # A token that is no number reads as zero, and a sample above maxval as maxval.
    cases.append(case("warn-corrupt-sample-p2", 2, b"P2\n3 1\n255\n10 x 300\n", [*corrupt, "maxval-255"],
                      [[(10,), (0,), (255,)]], 255, warnings=[CORRUPT]))
    cases.append(case("warn-corrupt-sample-p3-above-maxval", 3, b"P3\n2 1\n15\n1 2 3 4 16 6\n", [*corrupt, "maxval-15"],
                      [[(1, 2, 3), (4, 15, 6)]], 15, warnings=[CORRUPT]))
    cases.append(case("warn-corrupt-sample-p5-above-maxval", 5, b"P5\n3 1\n100\n" + bytes((0, 200, 100)), corrupt,
                      [[(0,), (100,), (100,)]], 100, warnings=[CORRUPT]))
    cases.append(case("warn-corrupt-sample-p7-above-maxval", 7,
                      pam_file([[(5, 999)], [(1000, 65535)]], 1000, "GRAYSCALE_ALPHA"), [*corrupt, "pam-d2"],
                      [[(5, 999)], [(1000, 1000)]], 1000, warnings=[CORRUPT]))
    return cases


def refusal(case_id, kind, data, extra=()):
    return case(case_id, kind, data, extra, outcome="refuse")


def refusal_cases():
    rows = pattern(2, 2, 1, 255)
    raster = raw_raster(rows, 255)
    five = pattern(2, 2, 5, 255)
    cases = [
        refusal("refuse-empty", 5, b""),
        refusal("refuse-magic-p8", 5, b"P8\n2 2\n255\n" + raster),
        refusal("refuse-magic-p0", 5, b"P0\n2 2\n255\n" + raster),
        refusal("refuse-cut-header", 6, b"P6 2"),
        refusal("refuse-cut-header-magic", 5, b"P5"),
        refusal("refuse-zero-width", 5, b"P5\n0 2\n255\n" + raster),
        refusal("refuse-zero-height", 6, b"P6\n2 0\n255\n" + raster),
        refusal("refuse-maxval-0", 5, b"P5\n2 2\n0\n" + raster),
        refusal("refuse-maxval-65536", 5, b"P5\n2 2\n65536\n" + raster * 2),
        refusal("refuse-maxval-0-plain", 2, b"P2\n2 2\n0\n0 0\n0 0\n"),
        refusal("refuse-size-not-a-number", 5, b"P5\ntwo 2\n255\n" + raster),
        refusal("refuse-negative-width", 5, b"P5\n-2 2\n255\n" + raster),
        # A comment makes the header 70,000 bytes longer than the 65,536 the decoder reads.
        refusal("refuse-header-over-65536", 5, b"P5\n#" + b"c" * 70000 + b"\n2 2\n255\n" + raster),
        # List N (c): a PAM of more than four planes is unsupported.
        refusal("refuse-p7-depth-5", 7, pam_file(five, 255, "RGB_ALPHA"), ["list-n-c"]),
        refusal("refuse-p7-depth-0", 7, pam_file(rows, 255, "GRAYSCALE", depth=0)),
        refusal("refuse-p7-no-width", 7, pam_file(rows, 255, header="P7\nHEIGHT 2\nDEPTH 1\nMAXVAL 255\nENDHDR\n")),
        refusal("refuse-p7-no-endhdr", 7, b"P7\nWIDTH 2\nHEIGHT 2\nDEPTH 1\nMAXVAL 255\n"),
        refusal("refuse-p7-maxval-0", 7, pam_file(rows, 0, "GRAYSCALE")),
        refusal("refuse-p7-maxval-65536", 7, pam_file(rows, 65536, "GRAYSCALE")),
    ]
    # List N (d): a zero, infinite or NaN scale is refused.
    one = [[(1, 2, 3)]]
    for name, scale in (("zero", "0.0"), ("negative-zero", "-0.0"), ("nan", "nan"), ("infinite", "inf"),
                        ("negative-infinite", "-inf")):
        cases.append(float_case(f"refuse-pf-scale-{name}", True, one, scale, ["list-n-d"], outcome="refuse"))
    cases.append(float_case("refuse-pf-zero-width", False, [[]], "-1.0", outcome="refuse"))
    cases.append(float_case("refuse-pf-cut-header", False, [[(1,)]], "-1.0", outcome="refuse"))
    cases[-1]["data"] = b"Pf\n1 1\n"
    return cases


def all_cases():
    cases = (bitmap_cases() + graymap_cases() + pam_cases() + float_cases() + trailing_cases() + damaged_cases()
             + refusal_cases())
    return sorted(cases, key=lambda entry: entry["id"])


def main(argv):
    parser = argparse.ArgumentParser(prog="pnm_generate.py")
    parser.add_argument("--out", required=True)
    parser.add_argument("--probes", action="store_true")
    args = parser.parse_args(argv)
    if os.path.lexists(args.out):
        print(f"pnm_generate.py: {args.out} exists", file=sys.stderr)
        return 1
    cases = all_cases()
    if args.probes:
        cases = [entry for entry in cases if any(group.startswith("list-") for group in entry["groups"])]
    write_cases(args.out, cases)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
