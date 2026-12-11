#!/usr/bin/env python3
"""Writes the bmp conformance inputs: deterministic BMP files built byte by byte, independent of the C# encoder.

bmp_generate.py --out <dir> [--probes]
bmp_generate.py --inputs

Writes <dir>/<id>.bmp per case, <dir>/cases.json and <dir>/expected/<id>.pam. cases.json is a list sorted by id of
{"id", "extension", "groups", "pixelFormat", "warnings", "outcome": "decode" | "refuse"}: the generator's own truth, the
answer spec section 3 and the record of list B (simple_lists.json) expect of the decoder. A case belongs to every
group it exercises (the groups of SimpleCorpus). A case whose payload is a committed case of another corpus also holds
"oracleCheck" (the library that wrote that corpus's reference) and "payload" ({"corpus", "case"}).

expected/<id>.pam holds the pixels of every decode case as a canonical rgba16 PAM, damaged cases included (the
recovery rule's pixels: everything decoded before the damage, zeros after it). --probes writes only the cases that
isolate a row of list B. --inputs prints, one per line, the repository path of each committed file of another corpus
the generator reads: what a checkout that fetches only the bmp corpus must fetch too.
"""

import argparse
import json
import os
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
CONFORMANCE = os.path.join(os.path.dirname(os.path.dirname(HERE)), "tests", "assets", "verification", "conformance")
TRANSPARENT = (0, 0, 0, 0)
BLACK = (0, 0, 0, 255)
TRUNCATED, CORRUPT_RLE = "bmp.truncated", "bmp.corrupt-rle"
BI_RGB, BI_RLE8, BI_RLE4, BI_BITFIELDS, BI_JPEG, BI_PNG, BI_ALPHABITFIELDS = range(7)
BI_RLE24 = 4
LCS_SRGB, PROFILE_EMBEDDED = 0x73524742, 0x4D424544
HEADER_GROUPS = (12, 16, 40, 52, 56, 64, 108, 124)
NESTED = {"png": ("png", "basn6a08", BI_PNG, "libpng"), "jpeg": ("jpeg", "synthetic-huff-base-444-q90", BI_JPEG, "libjpeg-turbo")}
# List B (j): the pairings of a compression of 3 to 6 with a bit count that are malformed.
MALFORMED_PAIRINGS = (
    [(3, bits) for bits in (0, 2, 4, 8, 24)]
    + [(4, bits) for bits in (1, 2, 4, 8, 16, 32)]
    + [(5, bits) for bits in (1, 2, 4, 8, 16, 24, 32)]
    + [(6, bits) for bits in (0, 1, 2, 4, 8, 24)]
)


def pam_bytes(rows):
    """A canonical rgba16 PAM of rows (top-down lists of 8-bit (r, g, b, a))."""
    header = f"P7\nWIDTH {len(rows[0])}\nHEIGHT {len(rows)}\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n"
    return header.encode("ascii") + b"".join(struct.pack(">4H", *(v * 257 for v in pixel)) for row in rows for pixel in row)


def palette_colours(count):
    return [((i * 67 + 29) % 256, (i * 131 + 71) % 256, (i * 193 + 113) % 256) for i in range(count)]


def index_rows(width, height, count):
    return [[(x * 3 + y * 5 + x * y) % count for x in range(width)] for y in range(height)]


def colour_rows(width, height):
    return [[((x * 53 + y * 17 + 11) % 256, (x * 29 + y * 83 + 97) % 256, (x * 11 + y * 41 + 201) % 256)
             for x in range(width)] for y in range(height)]


def opaque(rows):
    return [[(r, g, b, 255) for r, g, b in row] for row in rows]


def lookup(rows, colours):
    """The pixels of index rows: an index past the palette is opaque black (list B (d))."""
    return [[(*colours[v], 255) if v < len(colours) else BLACK for v in row] for row in rows]


def widen(value, bits):
    """List B (h): bit replication for a channel narrower than 8 bits, the top 8 bits for a wider one."""
    if bits >= 8:
        return value >> (bits - 8)
    out, filled = 0, 0
    while filled < 8:
        out, filled = (out << bits) | value, filled + bits
    return out >> (filled - 8)


def mask_field(mask):
    shift = (mask & -mask).bit_length() - 1 if mask else 0
    return shift, (mask >> shift).bit_length()


def masked_pixels(values, masks):
    """The pixels of packed values under (red, green, blue, alpha) masks; no alpha mask is opaque."""
    fields = [mask_field(mask) for mask in masks]
    rows = []
    for row in values:
        out = []
        for value in row:
            channels = [widen((value & mask) >> shift, bits) if mask else 0 for mask, (shift, bits) in zip(masks, fields)]
            out.append((channels[0], channels[1], channels[2], channels[3] if masks[3] else 255))
        rows.append(out)
    return rows


def pad4(data):
    return data + bytes(-len(data) % 4)


def pack_indexed(row, bits):
    out = bytearray((len(row) * bits + 7) // 8)
    for x, value in enumerate(row):
        out[x * bits // 8] |= value << (8 - bits - x * bits % 8)
    return pad4(bytes(out))


def pack_values(row, bits):
    return pad4(b"".join(struct.pack("<H" if bits == 16 else "<I", value) for value in row))


def pack24(row):
    return pad4(b"".join(bytes((b, g, r)) for r, g, b in row))


def stored(rows, top_down):
    return rows if top_down else rows[::-1]


def palette_bytes(colours, entry=4):
    return b"".join(bytes((b, g, r, 0))[:entry] for r, g, b in colours)


def info_header(size, width, height, bits, compression=BI_RGB, image_size=0, colors_used=0, masks=(0, 0, 0, 0),
                cs_type=LCS_SRGB, profile=(0, 0)):
    """An info header of size bytes: the 12-byte core header, the Windows header and its 52, 56, 108 and 124-byte
    extensions, or the OS/2 2.x header cut or extended to size (its fields past byte 40 are zero)."""
    if size == 12:
        return struct.pack("<IHHHH", 12, width, height, 1, bits)
    base = struct.pack("<IiiHHIIiiII", size, width, height, 1, bits, compression, image_size, 2835, 2835, colors_used, 0)
    if size in (52, 56):
        tail = struct.pack("<4I", *masks)
    elif size in (108, 124):
        tail = struct.pack("<4I", *masks) + struct.pack("<I", cs_type) + bytes(48) + struct.pack("<4I", 4, *profile, 0)
    else:
        tail = bytes(24)
    return (base + tail)[:size]


def bmp_file(header, body=b"", pixels=b"", offset=None, trailer=b""):
    """A file: the 14-byte file header, the info header, body (masks and palette), the pixel data and a trailer."""
    data = header + body + pixels + trailer
    offset = 14 + len(header) + len(body) if offset is None else offset
    return b"BM" + struct.pack("<IHHI", 14 + len(data), 0, 0, offset) + data


def groups_of(header, bits, compression, top_down, width, height, extra=()):
    groups = [f"h{header}"] if header in HEADER_GROUPS else []
    if bits:
        groups += [f"d{bits}", "topdown" if top_down else "bottomup"]
    groups.append(compression)
    if (width, height) == (1, 1):
        groups.append("size-1x1")
    elif width % 2 and width * bits % 32:
        groups.append("size-odd")
    return groups + list(extra)


def case(case_id, data, groups, rows=None, outcome="decode", warnings=(), **more):
    entry = {"id": case_id, "extension": "bmp", "groups": sorted(set(groups)), "pixelFormat": "Bgra8",
             "warnings": list(warnings), "outcome": outcome, "data": data}
    if rows is not None:
        entry["expected"] = pam_bytes(rows)
    entry.update(more)
    return entry


def indexed(case_id, header, bits, width, height, top_down=False, colours=None, colors_used=None, rows=None, extra=()):
    """An uncompressed palette image. colours are the entries the file holds; colors_used is the header's field (the
    count of colours by default; a core or 16-byte header has no such field and always holds 2^bits entries)."""
    count = 1 << bits
    colours = palette_colours(count if header < 40 else min(count, 16)) if colours is None else colours
    rows = index_rows(width, height, min(len(colours), count)) if rows is None else rows
    pixels = b"".join(pack_indexed(row, bits) for row in stored(rows, top_down))
    used = len(colours) if colors_used is None else colors_used
    head = info_header(header, width, -height if top_down else height, bits, BI_RGB, len(pixels), used)
    data = bmp_file(head, palette_bytes(colours, 3 if header == 12 else 4), pixels)
    return case(case_id, data, groups_of(header, bits, "rgb", top_down, width, height, extra),
                lookup(rows, colours[:count]))


def truecolour(case_id, header, bits, width, height, top_down=False, extra=(), fourth=0x5A):
    """A 24-bit image, or a 32-bit BI_RGB image whose fourth byte is not zero (list B (a))."""
    rows = colour_rows(width, height)
    if bits == 24:
        pixels = b"".join(pack24(row) for row in stored(rows, top_down))
    else:
        pixels = b"".join(pack_values([fourth << 24 | r << 16 | g << 8 | b for r, g, b in row], 32)
                          for row in stored(rows, top_down))
    head = info_header(header, width, -height if top_down else height, bits, BI_RGB, len(pixels))
    return case(case_id, bmp_file(head, b"", pixels), groups_of(header, bits, "rgb", top_down, width, height, extra),
                opaque(rows))


def packed(case_id, header, bits, width, height, masks, values, compression=BI_BITFIELDS, top_down=False, extra=()):
    """A 16 or 32-bit image of packed values. BI_RGB at 16 bits is 5-5-5; BI_BITFIELDS stores three masks after a
    40-byte header and BI_ALPHABITFIELDS four, and a header of 52 bytes or more holds them itself."""
    pixels = b"".join(pack_values(row, bits) for row in stored(values, top_down))
    head = info_header(header, width, -height if top_down else height, bits, compression, len(pixels), masks=masks)
    body = b""
    if header == 40 and compression != BI_RGB:
        body = struct.pack("<4I", *masks)[: 16 if compression == BI_ALPHABITFIELDS else 12]
    group = {BI_RGB: "rgb", BI_BITFIELDS: "bitfields", BI_ALPHABITFIELDS: "alphabitfields"}[compression]
    read = masks if header >= 56 or compression == BI_ALPHABITFIELDS else (*masks[:3], 0)
    return case(case_id, bmp_file(head, body, pixels), groups_of(header, bits, group, top_down, width, height, extra),
                masked_pixels(values, read))


def packed_values(width, height, limits, shifts):
    """Packed values whose channel k runs over 0..limits[k]-1 at bit shifts[k]."""
    return [[sum(((x * (k + 2) + y * (k + 3) + k) % limit) << shift for k, (limit, shift) in enumerate(zip(limits, shifts)))
             for x in range(width)] for y in range(height)]


def rle_stream(commands, kind):
    """The bytes of RLE commands: ("run", count, value), ("abs", values), ("eol",), ("eob",), ("delta", dx, dy),
    ("cut", declared, values) (an absolute run whose operand bytes end early). A value is a palette index, for RLE4
    runs a pair of indices, for RLE24 a colour."""
    out = bytearray()
    for command in commands:
        op = command[0]
        if op == "run":
            _, count, value = command
            out += bytes((count,)) + (bytes((value,)) if kind == 8 else bytes((value[0] << 4 | value[1],)) if kind == 4
                                      else bytes(value[::-1]))
        elif op in ("abs", "cut"):
            values = command[-1]
            out += bytes((0, len(values) if op == "abs" else command[1]))
            if kind == 8:
                body = bytes(values)
            elif kind == 4:
                nibbles = list(values) + [0] * (len(values) % 2)
                body = bytes(nibbles[i] << 4 | nibbles[i + 1] for i in range(0, len(nibbles), 2))
            else:
                body = b"".join(bytes(value[::-1]) for value in values)
            out += body + (bytes(len(body) % 2) if op == "abs" else b"")
        elif op == "delta":
            out += bytes((0, 2, command[1], command[2]))
        else:
            out += b"\0\0" if op == "eol" else b"\0\1"
    return bytes(out)


def rle_paint(commands, kind, width, height, colour):
    """The pixels the commands paint, top-down: a pixel no command paints is transparent (list B (c)), a run is
    clipped at the right edge, and painting stops at a run or delta above the top row."""
    rows = [[TRANSPARENT] * width for _ in range(height)]
    x = y = 0
    for command in commands:
        op = command[0]
        if op == "eob":
            break
        if op == "eol":
            x, y = 0, y + 1
        elif op == "delta":
            if y >= height:
                break
            x, y = x + command[1], y + command[2]
        else:
            if y >= height:
                break
            values = command[-1]
            if op == "run":
                values = [command[2][i % 2] for i in range(command[1])] if kind == 4 else [command[2]] * command[1]
            for value in values:
                if x < width:
                    rows[height - 1 - y][x] = colour(value)
                x += 1
    return rows


def rle_commands(rows, kind):
    """Runs for index rows (top-down), an end of line between rows and the end of bitmap after the last."""
    commands = []
    for number, row in enumerate(rows[::-1]):
        if number:
            commands.append(("eol",))
        x = 0
        while x < len(row):
            length = 1
            while x + length < len(row) and row[x + length] == row[x] and length < 255:
                length += 1
            commands.append(("run", length, (row[x], row[x]) if kind == 4 else row[x]))
            x += length
    return commands + [("eob",)]


def rle(case_id, header, kind, width, height, commands, colours=None, extra=(), warnings=(), cut=None, top_down=False,
        outcome="decode"):
    """An RLE8, RLE4 or RLE24 file of commands; cut drops the stream's bytes from that offset."""
    bits = kind
    colours = palette_colours(16 if kind == 4 else 32) if colours is None and kind != 24 else colours
    stream = rle_stream(commands, kind)[:cut]
    compression = {8: BI_RLE8, 4: BI_RLE4, 24: BI_RLE24}[kind]
    head = info_header(header, width, -height if top_down else height, bits, compression, len(stream),
                       0 if kind == 24 else len(colours))
    data = bmp_file(head, b"" if kind == 24 else palette_bytes(colours), stream)
    colour = (lambda value: (*value, 255)) if kind == 24 else (lambda value: (*colours[value], 255))
    groups = groups_of(header, bits, f"rle{kind}", top_down, width, height, extra)
    if outcome == "refuse":
        return case(case_id, data, groups, outcome="refuse")
    return case(case_id, data, groups, rle_paint(commands, kind, width, height, colour), warnings=warnings)


def run_rows(width, height, count):
    """Index rows made of runs, so run-length commands are worth writing."""
    return [[(x // (1 + (y + 1) % 4) + y) % count for x in range(width)] for y in range(height)]


def uncompressed_cases():
    return [
        indexed("h12-d1", 12, 1, 9, 4),
        indexed("h12-d4", 12, 4, 5, 5),
        indexed("h12-d8", 12, 8, 17, 15),
        truecolour("h12-d24", 12, 24, 5, 4),
        indexed("h16-d4", 16, 4, 7, 3),
        truecolour("h16-d24", 16, 24, 3, 2),
        indexed("h40-d1", 40, 1, 33, 5),
        indexed("h40-d1-1x1", 40, 1, 1, 1),
        indexed("h40-d2", 40, 2, 7, 4),
        indexed("h64-d2-topdown", 64, 2, 6, 3, top_down=True),
        indexed("h40-d4", 40, 4, 5, 6),
        indexed("h40-d4-topdown", 40, 4, 8, 3, top_down=True),
        indexed("h40-d8", 40, 8, 3, 5),
        indexed("h40-d8-1x1", 40, 8, 1, 1),
        indexed("h40-d8-topdown", 40, 8, 6, 4, top_down=True),
        truecolour("h40-d24", 40, 24, 5, 4),
        truecolour("h40-d24-1x1", 40, 24, 1, 1),
        truecolour("h40-d24-topdown", 40, 24, 7, 3, top_down=True),
        truecolour("h40-d32", 40, 32, 5, 4, extra=("list-b-a",)),
        truecolour("h40-d32-topdown", 40, 32, 4, 3, top_down=True, extra=("list-b-a",), fourth=0xFF),
        indexed("h48-d8", 48, 8, 4, 4),
        truecolour("h52-d24", 52, 24, 5, 3),
        truecolour("h56-d24", 56, 24, 4, 3),
        indexed("h64-d8", 64, 8, 5, 4),
        truecolour("h64-d24", 64, 24, 3, 3),
        truecolour("h108-d24", 108, 24, 5, 3),
        indexed("h108-d8", 108, 8, 6, 2),
        truecolour("h124-d24", 124, 24, 7, 2),
        truecolour("h124-d32", 124, 32, 2, 2, extra=("list-b-a",)),
    ]


def packed_cases():
    low555 = packed_values(5, 4, (4, 4, 4), (10, 5, 0))
    full555 = packed_values(7, 5, (32, 32, 32), (10, 5, 0))
    low565 = packed_values(3, 4, (4, 16, 4), (11, 5, 0))
    full565 = packed_values(7, 5, (32, 64, 32), (11, 5, 0))
    rgb888 = packed_values(5, 3, (256, 256, 256, 256), (16, 8, 0, 24))
    bgr888 = packed_values(4, 3, (256, 256, 256, 256), (0, 8, 16, 24))
    rgba = packed_values(5, 4, (256, 256, 256, 256), (16, 8, 0, 24))
    zero_alpha = packed_values(4, 3, (256, 256, 256), (16, 8, 0))
    deep = packed_values(6, 3, (1024, 1024, 1024), (20, 10, 0))
    m555, m565 = (0x7C00, 0x03E0, 0x001F, 0), (0xF800, 0x07E0, 0x001F, 0)
    m888, mbgr = (0x00FF0000, 0x0000FF00, 0x000000FF, 0), (0x000000FF, 0x0000FF00, 0x00FF0000, 0)
    m8888 = (0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000)
    m101010 = (0x3FF00000, 0x000FFC00, 0x000003FF, 0)
    m4444, m1555 = (0x0F00, 0x00F0, 0x000F, 0xF000), (0x7C00, 0x03E0, 0x001F, 0x8000)
    return [
        # A 5-bit value below 4 and a 6-bit value below 16 widen to the same byte by replication and by a shift.
        packed("h40-d16-low", 40, 16, 5, 4, m555, low555, BI_RGB),
        packed("h40-d16", 40, 16, 7, 5, m555, full555, BI_RGB, extra=("list-b-h",)),
        packed("h40-d16-bitfields-555-low", 40, 16, 5, 4, m555, low555, extra=("list-b-j",)),
        packed("h40-d16-bitfields-565-low", 40, 16, 3, 4, m565, low565, top_down=True, extra=("list-b-j",)),
        packed("h40-d16-bitfields-565", 40, 16, 7, 5, m565, full565, extra=("list-b-h",)),
        packed("h40-d32-bitfields", 40, 32, 5, 3, m888, rgb888, extra=("list-b-j",)),
        packed("h40-d32-bitfields-bgr", 40, 32, 4, 3, mbgr, bgr888, extra=("list-b-j",)),
        packed("h52-d32-bitfields", 52, 32, 5, 3, m888, rgb888, extra=("list-b-j",)),
        packed("h56-d32-bitfields-alpha", 56, 32, 5, 4, m8888, rgba, extra=("list-b-b",)),
        packed("h56-d32-bitfields-zero-alpha", 56, 32, 4, 3, m8888, zero_alpha, extra=("list-b-b", "list-b-k")),
        packed("h56-d16-bitfields-4444", 56, 16, 5, 4, m4444, packed_values(5, 4, (16, 16, 16, 16), (8, 4, 0, 12)),
               extra=("list-b-b", "list-b-h")),
        packed("h108-d32-bitfields-alpha", 108, 32, 5, 4, m8888, rgba, top_down=True, extra=("list-b-b",)),
        packed("h108-d32-bitfields-deep", 108, 32, 6, 3, m101010, deep, extra=("list-b-h",)),
        packed("h124-d32-bitfields-alpha", 124, 32, 5, 4, m8888, rgba, extra=("list-b-b",)),
        packed("h40-d32-alphabitfields", 40, 32, 5, 4, m8888, rgba, BI_ALPHABITFIELDS, extra=("list-b-b", "list-b-j")),
        packed("h40-d16-alphabitfields", 40, 16, 5, 4, m1555, packed_values(5, 4, (32, 32, 32, 2), (10, 5, 0, 15)),
               BI_ALPHABITFIELDS, extra=("list-b-b", "list-b-j")),
    ]


def palette_cases():
    """Lists B (d), (f) and (g): the palette's size, an index past it and the pixel offset."""
    cases = [
        indexed("h40-d8-colors-zero", 40, 8, 16, 16, colours=palette_colours(256), colors_used=0, extra=("list-b-f",),
                rows=[[y * 16 + x for x in range(16)] for y in range(16)]),
        indexed("h40-d4-colors-over", 40, 4, 8, 4, colours=palette_colours(20), colors_used=20, extra=("list-b-f",),
                rows=index_rows(8, 4, 16)),
        indexed("h40-d8-colors-three", 40, 8, 5, 2, colours=palette_colours(3), extra=("list-b-f",)),
        indexed("h40-d8-index-past-palette", 40, 8, 4, 2, colours=palette_colours(2), extra=("list-b-d",),
                rows=[[0, 1, 2, 255], [1, 5, 0, 1]]),
    ]
    # The pixel offset cuts a 16-entry palette after its fourth entry: those four are kept, the others are opaque
    # black, and the pixels are read at the offset.
    colours = palette_colours(4)
    rows = [[0, 1, 2, 3, 4], [3, 15, 1, 0, 2], [2, 2, 9, 1, 0]]
    pixels = b"".join(pack_indexed(row, 4) for row in rows[::-1])
    data = bmp_file(info_header(40, 5, 3, 4, BI_RGB, len(pixels), 0), palette_bytes(colours), pixels)
    cases.append(case("h40-d4-offset-in-palette", data, groups_of(40, 4, "rgb", False, 5, 3, ("list-b-f", "list-b-g")),
                      lookup(rows, colours)))
    return cases


def rle_cases():
    cases = [
        rle("h40-rle8", 40, 8, 9, 5, rle_commands(run_rows(9, 5, 7), 8)),
        rle("h40-rle8-1x1", 40, 8, 1, 1, [("run", 1, 3), ("eob",)]),
        rle("h64-rle8", 64, 8, 6, 3, rle_commands(run_rows(6, 3, 5), 8)),
        rle("h40-rle8-absolute", 40, 8, 7, 3, [
            ("abs", [1, 2, 3]), ("run", 4, 9), ("eol",),
            ("abs", [4, 5, 6, 7]), ("abs", [8, 9, 10]), ("eol",),
            ("run", 2, 11), ("abs", [12, 13, 14, 15, 16]), ("eob",)]),
        # Row 0 stops after three pixels, the delta skips into row 2, and the bitmap ends before row 3.
        rle("h40-rle8-unpainted", 40, 8, 6, 4, [
            ("run", 3, 1), ("eol",), ("run", 2, 2), ("delta", 2, 1), ("run", 2, 3), ("eob",)], extra=("list-b-c",)),
        rle("h40-rle8-eol-before-eob", 40, 8, 4, 2, [("run", 4, 1), ("eol",), ("run", 4, 2), ("eol",), ("eob",)]),
        rle("h40-rle4", 40, 4, 9, 5, rle_commands(run_rows(9, 5, 6), 4)),
        rle("h40-rle4-pairs", 40, 4, 7, 2, [("run", 7, (1, 2)), ("eol",), ("run", 3, (3, 4)), ("run", 4, (5, 5)),
                                            ("eob",)]),
        rle("h40-rle4-absolute", 40, 4, 8, 3, [
            ("abs", [1, 2, 3]), ("run", 5, (4, 6)), ("eol",),
            ("abs", [7, 8, 9, 10, 11]), ("abs", [12, 13, 14]), ("eol",),
            ("abs", [15, 0, 1, 2, 3, 4]), ("run", 2, (5, 6)), ("eob",)]),
        rle("h40-rle4-unpainted", 40, 4, 6, 4, [
            ("run", 2, (1, 2)), ("eol",), ("run", 1, (4, 4)), ("delta", 1, 2), ("run", 3, (3, 3)), ("eob",)],
            extra=("list-b-c",)),
        rle("h64-rle24", 64, 24, 5, 3, [
            ("run", 5, (200, 10, 30)), ("eol",), ("run", 2, (1, 2, 3)), ("run", 3, (250, 251, 252)), ("eol",),
            ("run", 5, (9, 90, 190)), ("eob",)], extra=("list-b-j",)),
        rle("h40-rle24-absolute", 40, 24, 6, 3, [
            ("abs", [(10, 20, 30), (40, 50, 60), (70, 80, 90)]), ("run", 3, (5, 6, 7)), ("eol",),
            ("run", 1, (100, 110, 120)), ("delta", 2, 1), ("abs", [(1, 1, 1), (2, 2, 2), (3, 3, 3)]), ("eob",)],
            extra=("list-b-c", "list-b-j")),
        rle("refuse-rle8-topdown", 40, 8, 4, 2, rle_commands(run_rows(4, 2, 3), 8), top_down=True, outcome="refuse",
            extra=("list-b-e", "refuse")),
    ]
    return cases


def nested_inputs():
    """Per nested group, the payload and the reference of its case in the png or jpeg corpus, as paths under
    CONFORMANCE."""
    inputs = {}
    for group, (corpus, name, _, _) in NESTED.items():
        with open(os.path.join(CONFORMANCE, corpus, "manifest.json"), encoding="utf-8") as f:
            row = next(row for row in json.load(f)["cases"] if row["id"] == name)
        inputs[group] = (f"{corpus}/{row['input']}", f"{corpus}/{row['reference']}")
    return inputs


def nested_cases():
    """BI_PNG and BI_JPEG: the payload is a committed case of the png or jpeg corpus, the expected pixels that corpus's
    reference, which libpng or libjpeg-turbo wrote."""
    cases = []
    inputs = nested_inputs()
    for group, (corpus, name, compression, library) in NESTED.items():
        contents = []
        for path in inputs[group]:
            with open(os.path.join(CONFORMANCE, path), "rb") as f:
                contents.append(f.read())
            if contents[-1].startswith(b"version https://git-lfs"):
                raise SystemExit(f"bmp_generate.py: conformance/{path} is a Git LFS pointer; fetch the corpus")
        payload, reference = contents
        fields = dict(line.split(" ", 1) for line in reference[: reference.index(b"ENDHDR\n")].decode("ascii").splitlines()
                      if " " in line)
        head = info_header(40, int(fields["WIDTH"]), int(fields["HEIGHT"]), 0, compression, len(payload))
        cases.append(case(f"h40-{group}", bmp_file(head, b"", payload), ["h40", group, "list-b-j"], expected=reference,
                          oracleCheck=library, payload={"corpus": corpus, "case": name}))
    return cases


def profile_case():
    """A 124-byte header with an embedded ICC profile after the pixel data."""
    profile = bytearray(132)
    profile[0:4] = struct.pack(">I", len(profile))
    profile[12:24] = b"mntrRGB XYZ "
    profile[36:40] = b"acsp"
    rows = colour_rows(5, 3)
    pixels = b"".join(pack24(row) for row in rows[::-1])
    head = info_header(124, 5, 3, 24, BI_RGB, len(pixels), cs_type=PROFILE_EMBEDDED,
                       profile=(124 + len(pixels), len(profile)))
    return case("h124-d24-icc", bmp_file(head, b"", pixels, trailer=bytes(profile)),
                groups_of(124, 24, "rgb", False, 5, 3, ("icc",)), opaque(rows))


def damaged_cases():
    """One recovered case per warning: the rows decoded before the damage are kept and everything after it is zero."""
    cases = []
    rows = colour_rows(5, 6)
    pixels = b"".join(pack24(row) for row in rows[::-1])
    head = info_header(40, 5, 6, 24, BI_RGB, len(pixels))
    kept = [[TRANSPARENT] * 5] * 3 + opaque(rows[3:])
    cases.append(case("warn-truncated-rows", bmp_file(head, b"", pixels[: 3 * 16]),
                      groups_of(40, 24, "rgb", False, 5, 6, ("warn-truncated",)), kept, warnings=[TRUNCATED]))
    # The file ends one byte into the third pixel of the third stored row: its first two pixels are kept.
    kept = [[TRANSPARENT] * 5] * 3 + [opaque(rows[3:4])[0][:2] + [TRANSPARENT] * 3] + opaque(rows[4:])
    cases.append(case("warn-truncated-pixel", bmp_file(head, b"", pixels[: 2 * 16 + 7]),
                      groups_of(40, 24, "rgb", False, 5, 6, ("warn-truncated",)), kept, warnings=[TRUNCATED]))
    colours = palette_colours(16)
    index = index_rows(6, 5, 16)
    pixels = b"".join(pack_indexed(row, 8) for row in index)
    head = info_header(40, 6, -5, 8, BI_RGB, len(pixels), 16)
    kept = lookup(index[:2], colours) + [[TRANSPARENT] * 6] * 3
    cases.append(case("warn-truncated-topdown", bmp_file(head, palette_bytes(colours), pixels[: 2 * 8]),
                      groups_of(40, 8, "rgb", True, 6, 5, ("warn-truncated",)), kept, warnings=[TRUNCATED]))
    commands = rle_commands(run_rows(8, 5, 7), 8)
    ends = [index for index, command in enumerate(commands) if command[0] == "eol"]
    cases.append(rle("warn-truncated-rle8", 40, 8, 8, 5, commands[: ends[1] + 2], extra=("warn-truncated",),
                     warnings=[TRUNCATED]))
    cases.append(rle("warn-truncated-rle8-operand", 40, 8, 8, 3, [("run", 8, 1), ("eol",), ("cut", 6, [2, 3, 4])],
                     extra=("warn-truncated",), warnings=[TRUNCATED]))
    cases.append(rle("warn-truncated-rle4", 40, 4, 8, 4, [("run", 8, (1, 2)), ("eol",), ("run", 5, (3, 3))],
                     extra=("warn-truncated",), warnings=[TRUNCATED]))
    # Three rows and three ends of line put the cursor above the top row; the run after them is not painted.
    cases.append(rle("warn-corrupt-rle8", 40, 8, 4, 3, [
        ("run", 4, 1), ("eol",), ("run", 4, 2), ("eol",), ("run", 4, 3), ("eol",), ("run", 4, 4), ("eob",)],
        extra=("warn-corrupt-rle",), warnings=[CORRUPT_RLE]))
    cases.append(rle("warn-corrupt-rle4-delta", 40, 4, 4, 3, [
        ("run", 4, (1, 1)), ("delta", 0, 3), ("run", 4, (2, 2)), ("eob",)],
        extra=("warn-corrupt-rle",), warnings=[CORRUPT_RLE]))
    return cases


def refusal(case_id, data, extra=()):
    return case(case_id, data, ["refuse", *extra], outcome="refuse")


def refusal_cases():
    good = truecolour("good", 40, 24, 4, 3)["data"]
    colours = palette_colours(256)
    index = index_rows(4, 3, 256)
    pixels8 = b"".join(pack_indexed(row, 8) for row in index[::-1])
    paletted = bmp_file(info_header(40, 4, 3, 8, BI_RGB, len(pixels8), 0), palette_bytes(colours), pixels8)
    pixels24 = good[54:]

    def with_header(**fields):
        values = {"size": 40, "width": 4, "height": 3, "bits": 24}
        values.update(fields)
        return bmp_file(info_header(**values), b"", pixels24)

    masks = struct.pack("<3I", 0x00FF0000, 0x0000FF00, 0x000000FF)
    packed32 = b"".join(pack_values([0x00102030] * 4, 32) for _ in range(3))
    cases = [
        refusal("refuse-cut-file-header", good[:10]),
        refusal("refuse-cut-header", good[:34]),
        refusal("refuse-cut-palette", paletted[: 54 + 4 * 100]),
        refusal("refuse-cut-masks", bmp_file(info_header(40, 4, 3, 32, BI_BITFIELDS), masks)[: 54 + 6]),
        refusal("refuse-zero-width", with_header(width=0)),
        refusal("refuse-zero-height", with_header(height=0)),
        refusal("refuse-negative-width", with_header(width=-4)),
        refusal("refuse-header-13", bmp_file(struct.pack("<I", 13) + info_header(16, 4, 3, 24)[4:13], b"", pixels24)),
        refusal("refuse-d3", with_header(bits=3)),
        refusal("refuse-d64", bmp_file(info_header(40, 4, 3, 64), b"", bytes(4 * 3 * 8))),
        refusal("refuse-compression-7", with_header(compression=7)),
        refusal("refuse-rle8-d4", bmp_file(info_header(40, 4, 3, 4, BI_RLE8, 2, 16), palette_bytes(colours[:16]), b"\0\1")),
        refusal("refuse-rle4-d8", bmp_file(info_header(40, 4, 3, 8, BI_RLE4, 2, 16), palette_bytes(colours[:16]), b"\0\1")),
        # OS/2 Huffman 1D: compression 3 with 1 bit (list B (j)).
        refusal("refuse-huffman", bmp_file(info_header(64, 8, 2, 1, 3, 4, 2), palette_bytes(colours[:2]), bytes(4)),
                ("list-b-j",)),
        refusal("refuse-offset-past-end", bmp_file(info_header(40, 4, 3, 24, BI_RGB, len(pixels24)), b"", pixels24,
                                                   offset=14 + 40 + len(pixels24) + 8), ("list-b-g",)),
        refusal("refuse-offset-in-header", bmp_file(info_header(40, 4, 3, 24, BI_RGB, len(pixels24)), b"", pixels24,
                                                    offset=30), ("list-b-g",)),
        refusal("refuse-offset-in-masks", bmp_file(info_header(40, 4, 3, 32, BI_BITFIELDS, len(packed32)), masks, packed32,
                                                   offset=14 + 40 + 4), ("list-b-g",)),
    ]
    for compression, bits in MALFORMED_PAIRINGS:
        head = info_header(40, 4, 3, bits, compression, 16, 16 if 0 < bits <= 8 else 0)
        body = palette_bytes(colours[: 1 << bits]) if 0 < bits <= 8 else masks if compression in (3, 6) else b""
        cases.append(refusal(f"refuse-c{compression}-d{bits}", bmp_file(head, body, bytes(48)), ("list-b-j",)))
    return cases


def all_cases():
    cases = (uncompressed_cases() + packed_cases() + palette_cases() + rle_cases() + nested_cases() + [profile_case()]
             + damaged_cases() + refusal_cases())
    return sorted(cases, key=lambda entry: entry["id"])


def write_cases(out, cases):
    """Writes each case's file, its expected pixels and cases.json (shared with ico_generate.py)."""
    os.makedirs(os.path.join(out, "expected"))
    listed = []
    for entry in cases:
        entry = dict(entry)
        with open(os.path.join(out, f"{entry['id']}.{entry['extension']}"), "wb") as f:
            f.write(entry.pop("data"))
        expected = entry.pop("expected", None)
        for name, data in (expected.items() if isinstance(expected, dict) else [(f"{entry['id']}.pam", expected)]):
            if data is not None:
                with open(os.path.join(out, "expected", name), "wb") as f:
                    f.write(data)
        listed.append(entry)
    with open(os.path.join(out, "cases.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(listed, indent=2) + "\n")


def main(argv):
    parser = argparse.ArgumentParser(prog="bmp_generate.py")
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--out")
    mode.add_argument("--inputs", action="store_true")
    parser.add_argument("--probes", action="store_true")
    args = parser.parse_args(argv)
    if args.inputs:
        for paths in nested_inputs().values():
            for path in paths:
                print(f"tests/assets/verification/conformance/{path}")
        return 0
    if os.path.lexists(args.out):
        print(f"bmp_generate.py: {args.out} exists", file=sys.stderr)
        return 1
    cases = all_cases()
    if args.probes:
        cases = [entry for entry in cases if any(group.startswith("list-") for group in entry["groups"])]
    write_cases(args.out, cases)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
