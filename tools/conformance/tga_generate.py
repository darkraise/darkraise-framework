#!/usr/bin/env python3
"""Writes the tga conformance inputs: deterministic TGA files built byte by byte, independent of the C# encoder.

tga_generate.py --out <dir> [--probes]

Writes <dir>/<id>.tga per case, <dir>/cases.json and <dir>/expected/<id>.pam. cases.json is a list sorted by id of
{"id", "extension", "groups", "pixelFormat", "warnings", "outcome": "decode" | "refuse"}: the generator's own truth, the
answer spec section 3 and the record of list T (simple_lists.json) expect of the decoder. A case belongs to every
group it exercises (the groups of SimpleCorpus).

expected/<id>.pam holds the pixels of every decode case as a canonical rgba16 PAM (gray is (v, v, v), opaque without
an alpha byte), damaged cases included (the recovery rule's pixels: every pixel wholly in the file before the damage,
in stored order, and zeros after it: transparent, or black for 8-bit gray). --probes writes only the cases that
isolate a row of list T.

The expected pixels come from read_raw() and read_rle() below, a model of the format's specification applied to the
bytes each file holds.
"""

import argparse
import json
import os
import struct
import sys

from bmp_generate import pam_bytes, write_cases

TRUNCATED, CORRUPT_RLE = "tga.truncated", "tga.corrupt-rle"
BLACK = (0, 0, 0, 255)
ORIGINS = {"bl": 0x00, "br": 0x10, "tl": 0x20, "tr": 0x30}
# The stored form of a pixel or colour-map entry by its bit count; gray is told apart by the image type.
COLOUR = {15: "555", 16: "555", 24: "bgr", 32: "bgra"}
GRAY = {8: "gray", 16: "gray-alpha"}
SIZES = {"555": 2, "bgr": 3, "bgra": 4, "gray": 1, "gray-alpha": 2, "index": 1}
FORMATS = {"gray": "Gray8", "gray-alpha": "GrayAlpha8"}


def stored(kind, x, y):
    """The bytes of a test pattern's pixel at (x, y)."""
    gray = (x * 23 + y * 41 + 5) & 255
    bgr = ((x * y * 3 + 7) & 255, (x * 5 + y * 71) & 255, (x * 37 + y * 11 + 1) & 255)
    if kind == "gray":
        return bytes((gray,))
    if kind == "gray-alpha":
        return bytes((gray, (x * 61 + y * 17) & 255))
    if kind == "555":
        return struct.pack("<H", ((x + y) & 1) << 15 | ((x * 3 + y) & 31) << 10 | ((x + y * 5) & 31) << 5
                           | ((x * 7 + y * 3 + 2) & 31))
    return bytes(bgr) if kind == "bgr" else bytes((*bgr, (x * 53 + y * 29) & 255))


def colour(kind, data, palette=None):
    """The (r, g, b, a) of a stored pixel. A 5-bit channel v widens to v * 255 / 31, truncating (list T (h)), and
    the top bit of a 16-bit pixel is ignored (list T (a)). An index outside the colour map is opaque black, and the
    index i of a map whose first index is f reads entry i - f (list T (d))."""
    if kind == "555":
        word = data[0] | data[1] << 8
        return (*((word >> shift & 31) * 255 // 31 for shift in (10, 5, 0)), 255)
    if kind == "bgr":
        return (data[2], data[1], data[0], 255)
    if kind == "bgra":
        return (data[2], data[1], data[0], data[3])
    if kind == "gray":
        return (data[0], data[0], data[0], 255)
    if kind == "gray-alpha":
        return (data[0], data[0], data[0], data[1])
    entry_kind, first, entries, _ = palette
    entry = data[0] - first
    return colour(entry_kind, entries[entry]) if 0 <= entry < len(entries) else BLACK


def read_raw(body, size, count):
    """The pixels wholly in an uncompressed body, in stored order, and the warning of a body that ends early."""
    whole = min(count, len(body) // size)
    return [body[at * size : (at + 1) * size] for at in range(whole)], (None if whole == count else TRUNCATED)


def read_rle(body, size, count):
    """The pixels of a run-length body, in stored order, and its warning: a body that ends before the last pixel is
    truncated, and a packet holding more pixels than the image has left is corrupt (the pixels that fit are kept)."""
    pixels, at = [], 0
    while len(pixels) < count:
        if at >= len(body):
            return pixels, TRUNCATED
        length = (body[at] & 127) + 1
        run = body[at] & 128
        at += 1
        if run:
            if at + size > len(body):
                return pixels, TRUNCATED
            fit = min(length, count - len(pixels))
            pixels += [body[at : at + size]] * fit
            at += size
            if fit < length:
                return pixels, CORRUPT_RLE
            continue
        for _ in range(length):
            if len(pixels) == count:
                return pixels, CORRUPT_RLE
            if at + size > len(body):
                return pixels, TRUNCATED
            pixels.append(body[at : at + size])
            at += size
    return pixels, None


def packets_of(pixels, limit=128):
    """Packets for a list of stored pixels: a run for two or more equal pixels, raw packets for the rest."""
    packets, at = [], 0
    while at < len(pixels):
        length = 1
        while at + length < len(pixels) and length < limit and pixels[at + length] == pixels[at]:
            length += 1
        if length >= 2:
            packets.append(("run", length, pixels[at]))
            at += length
            continue
        raw = []
        while at < len(pixels) and len(raw) < limit and not (at + 1 < len(pixels) and pixels[at + 1] == pixels[at]):
            raw.append(pixels[at])
            at += 1
        packets.append(("raw", raw))
    return packets


def packet_bytes(packets):
    out = bytearray()
    for packet in packets:
        if packet[0] == "run":
            out += bytes((0x80 | packet[1] - 1,)) + packet[2]
        else:
            out += bytes((len(packet[1]) - 1,)) + b"".join(packet[1])
    return bytes(out)


def reorder(rows, origin):
    """Display rows to stored rows, or back: the same two reversals either way."""
    rows = rows if origin[0] == "t" else rows[::-1]
    return [row[::-1] if origin[1] == "r" else row for row in rows]


def tga_file(image_type, width, height, bits, body, origin="bl", descriptor=0, palette=None, image_id=b""):
    _, first, entries, entry_bits = palette or (None, 0, [], 0)
    head = struct.pack("<BBBHHBHHHHBB", len(image_id), 1 if palette else 0, image_type, first, len(entries), entry_bits,
                       0, 0, width, height, bits, ORIGINS[origin] | descriptor)
    return head + image_id + b"".join(entries) + body


def with_footer(data, attributes=None):
    """Appends the version 2 footer, after an extension area holding the attributes type when one is given."""
    area = b"" if attributes is None else struct.pack("<H", 495) + bytes(492) + bytes((attributes,))
    return data + area + struct.pack("<II", len(data) if area else 0, 0) + b"TRUEVISION-XFILE.\x00"


def entry(case_id, data, groups, rows=None, pixel_format="Bgra8", outcome="decode", warnings=()):
    result = {"id": case_id, "extension": "tga", "groups": sorted(set(groups)), "pixelFormat": pixel_format,
              "warnings": list(warnings), "outcome": outcome, "data": data}
    if rows is not None:
        result["expected"] = pam_bytes(rows)
    return result


def picture(case_id, image_type, bits, width, height, origin="bl", extra=(), palette=None, rows=None, packets=None,
            cross=False, cut=None, warnings=(), image_id=b"", attributes=None, footer=False, coarse=1):
    """A decode case of one image. rows are display rows of stored pixels (a test pattern when not given); an RLE
    type stores one packet list per stored row, or one for the whole image with cross, or the packets given. cut
    keeps that many bytes of the pixel data. attributes appends an extension area with that attributes type, which
    makes the pixels opaque when it is 0, 1 or 2 (list T (b))."""
    base = image_type & 7
    kind = "index" if base == 1 else COLOUR[bits] if base == 2 else GRAY[bits]
    size = SIZES[kind]
    if rows is None:
        if kind == "index":
            rows = [[bytes((palette[1] + (x // coarse + y * 3) % len(palette[2]),)) for x in range(width)]
                    for y in range(height)]
        else:
            rows = [[stored(kind, x // coarse, y // coarse) for x in range(width)] for y in range(height)]
    stream = reorder(rows, origin)
    flat = [pixel for row in stream for pixel in row]
    if image_type < 8:
        body = b"".join(flat)
    elif packets is not None:
        body = packet_bytes(packets)
    elif cross:
        body = packet_bytes(packets_of(flat))
    else:
        body = b"".join(packet_bytes(packets_of(row)) for row in stream)
    if cut is not None:
        body = body[:cut]
    read, warning = (read_raw if image_type < 8 else read_rle)(body, size, width * height)
    if [warning] != list(warnings) and (warning or warnings):
        raise AssertionError(f"{case_id}: the pixel data gives {warning}")
    zero = BLACK if kind == "gray" else (0, 0, 0, 0)
    pixels = [colour(kind, data, palette) for data in read] + [zero] * (width * height - len(read))
    if attributes in (0, 1, 2):
        pixels = [(*pixel[:3], 255) for pixel in pixels]
    expected = reorder([pixels[at : at + width] for at in range(0, len(pixels), width)], origin)
    descriptor = 8 if kind in ("bgra", "gray-alpha") else 0
    data = tga_file(image_type, width, height, bits, body, origin, descriptor, palette, image_id=image_id)
    if footer or attributes is not None:
        data = with_footer(data, attributes)
    groups = [f"type{image_type}", f"d{bits}", f"origin-{origin}", *extra]
    if palette:
        groups.append(f"map{palette[3]}")
    if origin[1] == "r":
        groups.append("list-t-c")
    if kind == "555":
        groups += ["list-t-a", "list-t-h"]
    if palette and palette[0] == "555":
        groups.append("list-t-h")
    return entry(case_id, data, groups, expected, FORMATS.get(kind, "Bgra8"), warnings=warnings)


def colour_map(bits, count, first=0):
    """A colour map of count entries of a test pattern: (entry kind, first index, entries, entry bits)."""
    return (COLOUR[bits], first, [stored(COLOUR[bits], k * 5 + 1, k * 3 + 2) for k in range(count)], bits)


def plain_cases():
    cases = []
    for bits in (15, 16, 24, 32):
        cases.append(picture(f"type2-d{bits}", 2, bits, 7, 5, extra=["list-t-b"] if bits == 32 else []))
        cases.append(picture(f"type10-d{bits}", 10, bits, 9, 6, coarse=3))
        cases.append(picture(f"type1-map{bits}", 1, 8, 6, 5, palette=colour_map(bits, 13)))
        cases.append(picture(f"type9-map{bits}", 9, 8, 10, 4, palette=colour_map(bits, 5), coarse=2))
    for bits in (8, 16):
        cases.append(picture(f"type3-d{bits}", 3, bits, 5, 7))
        cases.append(picture(f"type11-d{bits}", 11, bits, 8, 6, coarse=2))
    for origin in ORIGINS:
        cases.append(picture(f"type2-d24-origin-{origin}", 2, 24, 5, 3, origin))
        cases.append(picture(f"type10-d32-origin-{origin}", 10, 32, 6, 4, origin, coarse=2))
        cases.append(picture(f"type1-map24-origin-{origin}", 1, 8, 4, 3, origin, palette=colour_map(24, 7)))
        cases.append(picture(f"type11-d8-origin-{origin}", 11, 8, 6, 3, origin, coarse=2))
    cases.append(picture("type2-d24-1x1", 2, 24, 1, 1))
    cases.append(picture("type10-d24-1x1", 10, 24, 1, 1))
    cases.append(picture("type2-d24-image-id", 2, 24, 3, 2, image_id=b"conformance"))
    cases.append(picture("type1-map24-256", 1, 8, 16, 16, "tl", palette=colour_map(24, 256)))
    cases.append(picture("type2-d32-footer", 2, 32, 4, 3, extra=["list-t-b"], footer=True))
    # Packets of 128 pixels, the longest a header byte holds, and a run cut into two.
    row = [bytes((x // 200,)) for x in range(300)]
    cases.append(picture("type11-d8-packets-128", 11, 8, 300, 2, "tl", rows=[row, [bytes((x & 255,)) for x in range(300)]]))
    return cases


def list_cases():
    cases = []
    # List T (h): every 5-bit value in each channel, the top bit set on the second half (list T (a)).
    rows = [[struct.pack("<H", (v >> 4) << 15 | v << shift) for v in range(32)] for shift in (10, 5, 0)]
    cases.append(picture("type2-d16-widen", 2, 16, 32, 3, "tl", rows=rows))
    cases.append(picture("type2-d15-widen", 2, 15, 32, 3, "tl", rows=rows))
    # List T (b): the attributes type of the extension area. 0, 1 and 2 make a 32-bit image opaque.
    for attributes in range(5):
        cases.append(picture(f"type2-d32-attributes-{attributes}", 2, 32, 4, 3, "tl", extra=["list-t-b"],
                             attributes=attributes))
    cases.append(picture("type10-d32-attributes-2", 10, 32, 6, 2, extra=["list-t-b"], attributes=2, coarse=2))
    # List T (d): a colour map whose first index is 2, and indices outside the map.
    three = colour_map(24, 3, first=2)
    cases.append(picture("type1-map24-first-2", 1, 8, 3, 1, "tl", ["list-t-d"], three,
                         rows=[[bytes((2,)), bytes((3,)), bytes((4,))]]))
    cases.append(picture("type1-map24-first-2-outside", 1, 8, 4, 1, "tl", ["list-t-d"], colour_map(24, 2, first=2),
                         rows=[[bytes((2,)), bytes((3,)), bytes((1,)), bytes((4,))]]))
    cases.append(picture("type1-map24-index-outside", 1, 8, 3, 1, "tl", ["list-t-d"], colour_map(24, 2),
                         rows=[[bytes((0,)), bytes((1,)), bytes((5,))]]))
    cases.append(picture("type9-map16-first-2", 9, 8, 6, 2, "bl", ["list-t-d"], colour_map(16, 4, first=2), coarse=2))
    cases.append(picture("type1-map32-index-outside", 1, 8, 2, 2, "bl", ["list-t-d"], colour_map(32, 3),
                         rows=[[bytes((0,)), bytes((3,))], [bytes((255,)), bytes((2,))]]))
    # List T (e): a run of four pixels and a raw packet of two in a 3x2 image, and runs that cross every row end.
    x, y, z = stored("bgr", 1, 1), stored("bgr", 2, 3), stored("bgr", 4, 2)
    cases.append(picture("type10-d24-packet-crosses-rows", 10, 24, 3, 2, "tl", ["list-t-e"], rows=[[x, x, x], [x, y, z]],
                         packets=[("run", 4, x), ("raw", [y, z])]))
    cases.append(picture("type10-d24-raw-crosses-rows", 10, 24, 3, 2, "bl", ["list-t-e"], rows=[[x, y, z], [z, y, x]],
                         packets=[("raw", [z, y, x, x, y]), ("run", 1, z)]))
    rows = [[stored("bgra", (x + 2) // 5 + y, 3) for x in range(5)] for y in range(4)]
    cases.append(picture("type10-d32-runs-cross-rows", 10, 32, 5, 4, "tl", ["list-t-e"], rows=rows, cross=True))
    cases.append(picture("type9-map24-runs-cross-rows", 9, 8, 7, 3, "tr", ["list-t-e"], colour_map(24, 1), cross=True))
    cases.append(picture("type11-d16-runs-cross-rows", 11, 16, 4, 4, "br", ["list-t-e"], cross=True, coarse=4))
    return cases


def damaged_cases():
    cases = []
    truncated, corrupt = ["warn-truncated"], ["warn-corrupt-rle"]
    # A cut at a packet boundary: the rows stored first (the bottom ones) are kept.
    whole = picture("whole", 10, 32, 6, 4, coarse=2)
    rows = reorder([[stored("bgra", x // 2, y // 2) for x in range(6)] for y in range(4)], "bl")
    two = len(b"".join(packet_bytes(packets_of(row)) for row in rows[:2]))
    cases.append(picture("warn-truncated-rle-d32", 10, 32, 6, 4, extra=truncated, cut=two, warnings=[TRUNCATED], coarse=2))
    cases.append(picture("warn-truncated-rle-d32-in-pixel", 10, 32, 6, 4, extra=truncated, cut=two + 3,
                         warnings=[TRUNCATED], coarse=2))
    if len(whole["data"]) <= 18 + two + 3:
        raise AssertionError("the cuts of warn-truncated-rle-d32 must fall inside its pixel data")
    rows = [[stored("gray", x // 2, y) for x in range(8)] for y in range(5)]
    three = len(b"".join(packet_bytes(packets_of(row)) for row in rows[:3]))
    cases.append(picture("warn-truncated-rle-gray", 11, 8, 8, 5, "tl", truncated, cut=three, warnings=[TRUNCATED], coarse=1,
                         rows=rows))
    cases.append(picture("warn-truncated-rle-d16", 10, 16, 6, 3, "tl", truncated, cut=7, warnings=[TRUNCATED], coarse=3))
    # Uncompressed files cut 30 bytes into their pixels: ten whole 24-bit pixels, and thirty indices.
    cases.append(picture("warn-truncated-raw-d24", 2, 24, 4, 4, "tl", truncated, cut=30, warnings=[TRUNCATED]))
    cases.append(picture("warn-truncated-raw-d24-in-pixel", 2, 24, 4, 4, "bl", truncated, cut=31, warnings=[TRUNCATED]))
    cases.append(picture("warn-truncated-raw-map24", 1, 8, 8, 5, "tl", truncated, colour_map(24, 4), cut=30,
                         warnings=[TRUNCATED]))
    cases.append(picture("warn-truncated-raw-gray", 3, 8, 5, 4, "bl", truncated, cut=7, warnings=[TRUNCATED]))
    cases.append(picture("warn-truncated-no-pixels", 2, 32, 2, 2, "tl", truncated, cut=0, warnings=[TRUNCATED]))
    # A packet that holds more pixels than the image has left.
    a, b = stored("bgr", 3, 1), stored("bgr", 5, 2)
    cases.append(picture("warn-corrupt-rle-run", 10, 24, 2, 1, "tl", corrupt, rows=[[a, a]], packets=[("run", 5, a)],
                         warnings=[CORRUPT_RLE]))
    cases.append(picture("warn-corrupt-rle-raw", 10, 24, 3, 2, "bl", corrupt, rows=[[a, a, a], [b, b, a]],
                         packets=[("run", 2, b), ("raw", [a, a, a, a, b, b])], warnings=[CORRUPT_RLE]))
    gray = [bytes((v,)) for v in (9, 200, 201, 202, 203, 204)]
    cases.append(picture("warn-corrupt-rle-gray", 11, 8, 3, 2, "tl", corrupt, rows=[[gray[0]] * 3, gray[1:4]],
                         packets=[("run", 3, gray[0]), ("raw", gray[1:])], warnings=[CORRUPT_RLE]))
    return cases


def refusal(case_id, data, extra=()):
    return entry(case_id, data, ["refuse", *extra], outcome="refuse")


def refusal_cases():
    body = b"".join(stored("bgr", x, y) for y in range(2) for x in range(2))
    index = bytes((0, 1, 2, 3))
    four = colour_map(24, 4)
    cases = []
    # List T (f): the interleaved types and non-zero interleave bits are unsupported.
    cases.append(refusal("refuse-type-32", tga_file(32, 2, 2, 8, index, palette=four), ["list-t-f"]))
    cases.append(refusal("refuse-type-33", tga_file(33, 2, 2, 8, index, palette=four), ["list-t-f"]))
    cases.append(refusal("refuse-interleave-two-way", tga_file(2, 2, 2, 24, body, descriptor=0x40), ["list-t-f"]))
    cases.append(refusal("refuse-interleave-four-way", tga_file(2, 2, 2, 24, body, "tl", descriptor=0x80), ["list-t-f"]))
    # List T (g): a colour-mapped type with no colour map, type 0 and unknown types are malformed.
    cases.append(refusal("refuse-type-1-no-map", tga_file(1, 2, 2, 8, index), ["list-t-g"]))
    cases.append(refusal("refuse-type-9-no-map", tga_file(9, 2, 2, 8, packet_bytes([("raw", [index[k : k + 1] for k in range(4)])])),
                         ["list-t-g"]))
    cases.append(refusal("refuse-type-0", tga_file(0, 2, 2, 24, b""), ["list-t-g"]))
    cases.append(refusal("refuse-type-4", tga_file(4, 2, 2, 24, body), ["list-t-g"]))
    cases.append(refusal("refuse-type-12", tga_file(12, 2, 2, 24, body), ["list-t-g"]))
    cases.append(refusal("refuse-depth-12", tga_file(2, 2, 2, 12, body)))
    cases.append(refusal("refuse-zero-width", tga_file(2, 0, 2, 24, body)))
    cases.append(refusal("refuse-zero-height", tga_file(2, 2, 0, 24, body)))
    cases.append(refusal("refuse-cut-header", tga_file(2, 2, 2, 24, body)[:10]))
    cases.append(refusal("refuse-empty", b""))
    # The file ends inside the second of four colour-map entries.
    cases.append(refusal("refuse-cut-map", tga_file(1, 2, 2, 8, b"", palette=four)[: 18 + 4]))
    return cases


def all_cases():
    return sorted(plain_cases() + list_cases() + damaged_cases() + refusal_cases(), key=lambda case: case["id"])


def main(argv):
    parser = argparse.ArgumentParser(prog="tga_generate.py")
    parser.add_argument("--out", required=True)
    parser.add_argument("--probes", action="store_true")
    args = parser.parse_args(argv)
    if os.path.lexists(args.out):
        print(f"tga_generate.py: {args.out} exists", file=sys.stderr)
        return 1
    cases = all_cases()
    if args.probes:
        cases = [case for case in cases if any(group.startswith("list-") for group in case["groups"])]
    write_cases(args.out, cases)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
