#!/usr/bin/env python3
"""Writes the qoi conformance inputs: deterministic QOI files built chunk by chunk, independent of the C# encoder.

qoi_generate.py --out <dir> [--probes]

Writes <dir>/<id>.qoi per case, <dir>/cases.json and <dir>/expected/<id>.pam. cases.json is a list sorted by id of
{"id", "extension", "groups", "pixelFormat", "warnings", "outcome": "decode" | "refuse"}: the generator's own truth, the
answer spec section 3 and the record of list Q (simple_lists.json) expect of the decoder. A case belongs to every
group it exercises (the groups of SimpleCorpus); the op- groups are read from the chunks its stream holds.

expected/<id>.pam holds the pixels of every decode case as a canonical rgba16 PAM (a 3-channel file is opaque),
damaged cases included (the recovery rule's pixels: every pixel whose chunk is wholly in the file, zeros after it).
--probes writes only the cases that isolate a row of list Q.

The expected pixels come from decode() below, a model of the format's specification; the files a photograph-like
image is stored in come from encode(), and the generator fails unless decode() returns the pixels encode() was given.
"""

import argparse
import json
import os
import struct
import sys

from bmp_generate import pam_bytes, write_cases

TRUNCATED = "qoi.truncated"
END = bytes(7) + b"\x01"
START = (0, 0, 0, 255)


def header(width, height, channels=4, colourspace=0, magic=b"qoif"):
    return magic + struct.pack(">IIBB", width, height, channels, colourspace)


def rgb(r, g, b):
    return bytes((0xFE, r, g, b))


def rgba(r, g, b, a):
    return bytes((0xFF, r, g, b, a))


def index(slot):
    return bytes((slot,))


def diff(dr, dg, db):
    return bytes((0x40 | (dr + 2) << 4 | (dg + 2) << 2 | (db + 2),))


def luma(dg, dr_dg, db_dg):
    return bytes((0x80 | (dg + 32), (dr_dg + 8) << 4 | (db_dg + 8)))


def run(count):
    return bytes((0xC0 | (count - 1),))


def slot(pixel):
    r, g, b, a = pixel
    return (r * 3 + g * 5 + b * 7 + a * 11) % 64


def decode(stream, count):
    """The first count pixels of a chunk stream as (r, g, b, a), the op- groups of the chunks read, and whether the
    stream ended before the last pixel (a chunk not wholly in the stream gives no pixel)."""
    table = [(0, 0, 0, 0)] * 64
    pixel = START
    pixels, ops, at = [], set(), 0
    while len(pixels) < count:
        if at >= len(stream):
            return pixels, ops, True
        first = stream[at]
        length = 4 if first == 0xFE else 5 if first == 0xFF else 2 if first >> 6 == 2 else 1
        if at + length > len(stream):
            return pixels, ops, True
        repeat = 1
        if first == 0xFE:
            pixel = (stream[at + 1], stream[at + 2], stream[at + 3], pixel[3])
            ops.add("op-rgb")
        elif first == 0xFF:
            pixel = tuple(stream[at + 1 : at + 5])
            ops.add("op-rgba")
        elif first >> 6 == 0:
            pixel = table[first]
            ops.add("op-index")
        elif first >> 6 == 1:
            pixel = ((pixel[0] + (first >> 4 & 3) - 2) & 255, (pixel[1] + (first >> 2 & 3) - 2) & 255,
                     (pixel[2] + (first & 3) - 2) & 255, pixel[3])
            ops.add("op-diff")
        elif first >> 6 == 2:
            second = stream[at + 1]
            green = (first & 63) - 32
            pixel = ((pixel[0] + green - 8 + (second >> 4)) & 255, (pixel[1] + green) & 255,
                     (pixel[2] + green - 8 + (second & 15)) & 255, pixel[3])
            ops.add("op-luma")
        else:
            repeat = (first & 63) + 1
            ops.add("op-run")
        table[slot(pixel)] = pixel
        at += length
        pixels += [pixel] * min(repeat, count - len(pixels))
    return pixels, ops, False


def signed(value):
    return (value + 128 & 255) - 128


def encode(pixels, channels):
    """A chunk stream for pixels, each stored in the shortest chunk that holds it: a run, an index entry, a small
    difference, a luma difference, then the full colour."""
    table = [(0, 0, 0, 0)] * 64
    previous = START
    stream, repeat = bytearray(), 0
    for position, pixel in enumerate(pixels):
        if channels == 3:
            pixel = (*pixel[:3], 255)
        if pixel == previous:
            repeat += 1
            if repeat == 62 or position == len(pixels) - 1:
                stream += run(repeat)
                repeat = 0
            continue
        if repeat:
            stream += run(repeat)
            repeat = 0
        dr, dg, db = (signed(pixel[k] - previous[k]) for k in range(3))
        if table[slot(pixel)] == pixel:
            stream += index(slot(pixel))
        elif pixel[3] != previous[3]:
            stream += rgba(*pixel)
        elif all(-2 <= d <= 1 for d in (dr, dg, db)):
            stream += diff(dr, dg, db)
        elif -32 <= dg <= 31 and -8 <= dr - dg <= 7 and -8 <= db - dg <= 7:
            stream += luma(dg, dr - dg, db - dg)
        else:
            stream += rgb(*pixel[:3])
        table[slot(pixel)] = pixel
        previous = pixel
    return bytes(stream)


def photograph(width, height, channels):
    """Smooth ramps with flat patches, repeated colours and noise, so every chunk kind is used."""
    state = 12345
    pixels = []
    for y in range(height):
        for x in range(width):
            state = (state * 1103515245 + 12345) & 0x7FFFFFFF
            noise = state >> 16 & 255
            if x % 11 < 4 and y % 5 < 2:
                pixel = (40, 80, 120, 255)
            elif (x + y) % 13 == 0:
                pixel = (noise, 255 - noise, noise * 7 & 255, 255 if channels == 3 else noise | 1)
            elif x % 7 == 3:
                pixel = (200, 10, 10, 128 if channels == 4 else 255)
            else:
                pixel = (x * 6 & 255, (y * 9 + (noise & 3)) & 255, (x + y) * 3 & 255, 255)
            pixels.append(pixel)
    return pixels


def rows_of(pixels, width, channels):
    opaque = [pixel if channels == 4 else (*pixel[:3], 255) for pixel in pixels]
    return [opaque[at : at + width] for at in range(0, len(opaque), width)]


def case(case_id, width, height, stream, groups=(), channels=4, colourspace=0, marker=True, warnings=()):
    """A decode case of width x height pixels from stream. A damaged case is one whose stream ends early: the pixels
    it holds are kept and the rest are zero in every sample the delivered format has."""
    pixels, ops, short = decode(stream, width * height)
    if short != bool(warnings):
        raise AssertionError(f"{case_id}: the stream {'ends early' if short else 'holds every pixel'}")
    pixels += [(0, 0, 0, 0)] * (width * height - len(pixels))
    data = header(width, height, channels, colourspace) + stream + (END if marker else b"")
    return {"id": case_id, "extension": "qoi", "groups": sorted({"rgb" if channels == 3 else "rgba", *ops, *groups}),
            "pixelFormat": "Rgb8" if channels == 3 else "Rgba8", "warnings": list(warnings), "outcome": "decode",
            "data": data, "expected": pam_bytes(rows_of(pixels, width, channels))}


def encoded(case_id, width, height, channels, colourspace):
    pixels = photograph(width, height, channels)
    stream = encode(pixels, channels)
    entry = case(case_id, width, height, stream, channels=channels, colourspace=colourspace)
    if entry["expected"] != pam_bytes(rows_of(pixels, width, channels)):
        raise AssertionError(f"{case_id}: the stream does not decode to its pixels")
    return entry


def chunk_cases():
    cases = [
        case("rgba-1x1", 1, 1, rgba(10, 20, 30, 40)),
        case("rgb-1x1", 1, 1, rgb(200, 100, 50), channels=3),
        encoded("rgba-photo-33x17", 33, 17, 4, 0),
        encoded("rgb-photo-33x17-linear", 33, 17, 3, 1),
        encoded("rgba-photo-7x3-linear", 7, 3, 4, 1),
        encoded("rgb-photo-64x64", 64, 64, 3, 0),
        # Differences wrap around in both directions.
        case("rgba-diff-wrap", 6, 1, diff(-2, -2, -2) + diff(1, 1, 1) + diff(1, 1, 1) + diff(1, -2, 0)
             + rgb(255, 0, 128) + diff(1, -1, 1)),
        case("rgba-luma-extremes", 5, 1, luma(-32, -8, -8) + luma(31, 7, 7) + luma(0, 0, 0) + luma(-32, 7, -8)
             + luma(31, -8, 7)),
        # 200 pixels: one colour, then runs of 62, 62 and 13, a second colour and a run of 61.
        case("rgba-run-62-and-longer", 20, 10, rgb(1, 2, 3) + run(62) + run(62) + run(13) + rgba(9, 8, 7, 6) + run(61)),
        case("rgb-run-1", 3, 1, rgb(50, 60, 70) + run(1) + run(1), channels=3),
        # An index chunk reads the entry a colour was stored in; a colour hashing to a used entry replaces it.
        case("rgba-index-replaced", 6, 1, rgb(1, 0, 0) + rgb(0, 0, 0) + index(slot((1, 0, 0, 255)))
             + rgb(0, 2, 63) + index(slot((1, 0, 0, 255))) + index(slot((0, 0, 0, 255)))),
    ]
    if slot((1, 0, 0, 255)) != slot((0, 2, 63, 255)):
        raise AssertionError("rgba-index-replaced needs two colours of one index entry")
    return cases


def list_cases():
    opaque_black = slot(START)
    seven = slot((1, 2, 3, 7))
    if seven == slot((1, 2, 3, 255)):
        raise AssertionError("rgb-alpha-state needs an alpha that changes the index entry")
    return [
        # List Q (a): a run before any colour repeats (0, 0, 0, 255), and an unused index entry is (0, 0, 0, 0).
        case("rgba-initial-run", 3, 2, run(3) + index(opaque_black) + index(0) + run(1), ["list-q-a"]),
        case("rgba-initial-index", 2, 2, index(5) + diff(1, 1, 1) + rgb(9, 9, 9) + rgba(9, 9, 9, 255), ["list-q-a"]),
        case("rgb-initial-run", 2, 1, run(2), ["list-q-a"], channels=3),
        # List Q (b): the alpha an RGBA chunk sets in a 3-channel file picks the index entry of later colours. The
        # entry of (1, 2, 3) with alpha 7 holds it; its entry with alpha 255 is unused and reads as black.
        case("rgb-alpha-state", 4, 1, rgba(10, 20, 30, 7) + rgb(1, 2, 3) + index(slot((1, 2, 3, 255))) + index(seven),
             ["list-q-b"], channels=3),
        # List Q (c): no end marker. qoi.h never reads the last eight bytes of a file as chunks and repeats the pixel
        # before them, which runs of one pixel do too; in the second file those bytes hold colours.
        case("rgba-no-marker-runs", 4, 4, rgba(200, 100, 50, 25) + diff(1, 0, -1) + run(5) + rgb(3, 2, 1) + run(1) * 8,
             ["list-q-c"], marker=False),
        case("rgba-no-marker", 3, 1, rgb(1, 2, 3) + rgb(4, 5, 6) + rgb(7, 8, 9), ["list-q-c"], marker=False),
    ]


def damaged_cases():
    """Files that end with pixels still owed. In the first the last chunk before the end is a transparent black
    pixel and the last eight bytes repeat it, so qoi.h's padding (the pixel before those bytes) is the rule's zeros."""
    groups = ["warn-truncated"]
    stream = encode(photograph(4, 4, 3), 3)
    return [
        case("warn-truncated-zero-pixel", 6, 4, rgba(10, 20, 30, 255) + run(5) + rgba(0, 0, 0, 0) + run(1) * 8, groups,
             marker=False, warnings=[TRUNCATED]),
        case("warn-truncated-rgb", 4, 4, stream[: len(stream) // 2], groups, channels=3, marker=False,
             warnings=[TRUNCATED]),
        # The file ends two bytes into a colour's three.
        case("warn-truncated-operand", 3, 2, rgb(1, 2, 3) + run(2) + rgb(4, 5, 6)[:3], groups, marker=False,
             warnings=[TRUNCATED]),
        case("warn-truncated-header-only", 2, 2, b"", groups, marker=False, warnings=[TRUNCATED]),
    ]


def refusal(case_id, data):
    return {"id": case_id, "extension": "qoi", "groups": ["refuse"], "pixelFormat": "Rgba8", "warnings": [],
            "outcome": "refuse", "data": data}


def refusal_cases():
    body = rgb(1, 2, 3) + run(3) + END
    return [
        refusal("refuse-magic", header(2, 2, magic=b"qoig") + body),
        refusal("refuse-channels-5", header(2, 2, channels=5) + body),
        refusal("refuse-channels-2", header(2, 2, channels=2) + body),
        refusal("refuse-colourspace-2", header(2, 2, colourspace=2) + body),
        refusal("refuse-zero-width", header(0, 2) + body),
        refusal("refuse-zero-height", header(2, 0) + body),
        refusal("refuse-cut-header", header(2, 2)[:10]),
        refusal("refuse-empty", b""),
    ]


def all_cases():
    return sorted(chunk_cases() + list_cases() + damaged_cases() + refusal_cases(), key=lambda entry: entry["id"])


def main(argv):
    parser = argparse.ArgumentParser(prog="qoi_generate.py")
    parser.add_argument("--out", required=True)
    parser.add_argument("--probes", action="store_true")
    args = parser.parse_args(argv)
    if os.path.lexists(args.out):
        print(f"qoi_generate.py: {args.out} exists", file=sys.stderr)
        return 1
    cases = all_cases()
    if args.probes:
        cases = [entry for entry in cases if any(group.startswith("list-") for group in entry["groups"])]
    write_cases(args.out, cases)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
