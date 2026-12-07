#!/usr/bin/env python3
"""Writes the ico conformance inputs: deterministic icons and cursors built byte by byte, independent of the C# encoder.

ico_generate.py --out <dir> [--probes]

Writes <dir>/<id>.ico or <dir>/<id>.cur per case, <dir>/cases.json and <dir>/expected/<id>-<k>.pam. cases.json is a
list sorted by id of {"id", "extension", "groups", "pixelFormat", "warnings", "outcome": "decode" | "refuse"}: the
generator's own truth, the answer spec section 3 and the record of list I (simple_lists.json) expect of the decoder.
A decode case also holds "entries" (directory order, each {"size": [w, h], "bits", "kept", "kind": "bmp" | "png",
"hotspot": [x, y]}; an entry the decoder drops has "kept" false), "frameSizes" (the kept entries best first: most
pixels, then the higher bit depth, then directory order) and "frameEntries" (the directory index of each frame).

expected/<id>-<k>.pam holds frame k of every decode case as a canonical rgba16 PAM, damaged cases included. A PNG
entry is written here with stored deflate blocks, so its bytes do not depend on the zlib build. --probes writes only
the cases that isolate a row of list I.
"""

import argparse
import os
import struct
import sys
import zlib

from bmp_generate import (TRANSPARENT, colour_rows, index_rows, info_header, pack24, pack_indexed, pack_values,
                          palette_bytes, palette_colours, pam_bytes, write_cases)

TRUNCATED, CORRUPT_ENTRY = "ico.truncated", "ico.corrupt-entry"
PNG_SIGNATURE = b"\x89PNG\r\n\x1a\n"


def mask_rows(width, height):
    return [[(x + 2 * y) % 3 == 0 for x in range(width)] for y in range(height)]


def alpha_rows(width, height):
    return [[(x * 40 + y * 90 + 15) % 256 for x in range(width)] for y in range(height)]


def png_chunk(kind, data):
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))


def png_bytes(rows, corrupt_crc=False):
    """An 8-bit RGBA PNG of rows, its zlib stream made of stored blocks."""
    raw = b"".join(b"\0" + bytes(value for pixel in row for value in pixel) for row in rows)
    blocks = b""
    for start in range(0, len(raw), 65535):
        part = raw[start : start + 65535]
        blocks += bytes((start + 65535 >= len(raw),)) + struct.pack("<HH", len(part), len(part) ^ 0xFFFF) + part
    idat = png_chunk(b"IDAT", b"\x78\x01" + blocks + struct.pack(">I", zlib.adler32(raw)))
    if corrupt_crc:
        idat = idat[:-1] + bytes((idat[-1] ^ 0xFF,))
    header = struct.pack(">IIBBBBB", len(rows[0]), len(rows), 8, 6, 0, 0, 0)
    return PNG_SIGNATURE + png_chunk(b"IHDR", header) + idat + png_chunk(b"IEND", b"")


def png_entry(width, height, directory=None, hotspot=(0, 0), **more):
    """A PNG entry; directory is the size its directory bytes claim (list I (g): the IHDR's size is the entry's)."""
    pixels = [[(*colour, alpha) for colour, alpha in zip(colours, alphas)]
              for colours, alphas in zip(colour_rows(width, height), alpha_rows(width, height))]
    entry = {"payload": png_bytes(pixels), "size": (width, height), "directory": directory or (width, height),
             "bits": 32, "kind": "png", "hotspot": hotspot, "pixels": pixels, "kept": True}
    entry.update(more)
    return entry


def bmp_entry(width, height, bits, directory=None, hotspot=(0, 0), zero_alpha=False, **more):
    """A bitmap entry: a 40-byte header whose height counts the XOR and AND rows, a full palette below 16 bits, the XOR
    rows and the 1-bit AND rows, both bottom-up. Below 32 bits the AND mask gives the alpha (list I (a)); at 32 bits
    the stored alpha does, and the mask only when every stored alpha is zero (list I (b)). "sizes" holds the lengths
    of the header with the palette, of the XOR rows and of the AND rows."""
    mask = mask_rows(width, height)
    palette = b""
    alphas = None
    if bits <= 8:
        colours = palette_colours(1 << bits)
        index = index_rows(width, height, 1 << bits)
        xor = b"".join(pack_indexed(row, bits) for row in index[::-1])
        rgb = [[colours[value] for value in row] for row in index]
        palette = palette_bytes(colours)
    elif bits == 24:
        rgb = colour_rows(width, height)
        xor = b"".join(pack24(row) for row in rgb[::-1])
    else:
        rgb = colour_rows(width, height)
        alphas = [[0] * width for _ in range(height)] if zero_alpha else alpha_rows(width, height)
        xor = b"".join(pack_values([a << 24 | r << 16 | g << 8 | b for (r, g, b), a in zip(row, alpha)], 32)
                       for row, alpha in zip(rgb[::-1], alphas[::-1]))
    and_rows = b"".join(pack_indexed([int(bit) for bit in row], 1) for row in mask[::-1])
    header = info_header(40, width, 2 * height, bits, 0, len(xor) + len(and_rows))
    if alphas is not None and not zero_alpha:
        pixels = [[(*colour, alpha) for colour, alpha in zip(colours, row)] for colours, row in zip(rgb, alphas)]
    else:
        pixels = [[(*colour, 0 if masked else 255) for colour, masked in zip(colours, row)] for colours, row in zip(rgb, mask)]
    entry = {"payload": header + palette + xor + and_rows, "size": (width, height), "directory": directory or (width, height),
             "bits": bits, "kind": "bmp", "hotspot": hotspot, "pixels": pixels, "kept": True,
             "sizes": (len(header) + len(palette), len(xor), len(and_rows))}
    entry.update(more)
    return entry


def icon_bytes(entries, cursor=False, count=None):
    """The file: the 6-byte header, one 16-byte directory entry per entry and the payloads in order. An entry may give
    its own "offset" (its payload is then not written) and "length"."""
    directory_size = 6 + 16 * len(entries)
    directory, body = b"", b""
    for entry in entries:
        offset = entry.get("offset", directory_size + len(body))
        length = entry.get("length", len(entry["payload"]))
        width, height = entry["directory"]
        words = entry["hotspot"] if cursor else (1, entry["bits"])
        directory += struct.pack("<BBBBHHII", width & 0xFF, height & 0xFF, 0, 0, *words, length, offset)
        if "offset" not in entry:
            body += entry["payload"]
    return struct.pack("<HHH", 0, 2 if cursor else 1, len(entries) if count is None else count) + directory + body


def frame_order(entries):
    kept = [index for index, entry in enumerate(entries) if entry["kept"]]
    return sorted(kept, key=lambda index: (-entries[index]["size"][0] * entries[index]["size"][1],
                                           -entries[index]["bits"], index))


def case(case_id, entries, groups=(), cursor=False, warnings=(), data=None):
    groups = {"cur" if cursor else "ico", *groups}
    for entry in entries:
        if entry["kept"]:
            groups.add("png" if entry["kind"] == "png" else f"bmp-d{entry['bits']}")
    order = frame_order(entries)
    return {
        "id": case_id, "extension": "cur" if cursor else "ico", "groups": sorted(groups), "pixelFormat": "Bgra8",
        "warnings": list(warnings), "outcome": "decode",
        "entries": [{"size": list(entry["size"]), "bits": entry["bits"], "kept": entry["kept"], "kind": entry["kind"],
                     "hotspot": list(entry["hotspot"])} for entry in entries],
        "frameSizes": [list(entries[index]["size"]) for index in order],
        "frameEntries": order,
        "data": icon_bytes(entries, cursor) if data is None else data,
        "expected": {f"{case_id}-{frame}.pam": pam_bytes(entries[index]["pixels"]) for frame, index in enumerate(order)},
    }


def refusal(case_id, data, groups=(), cursor=False):
    return {"id": case_id, "extension": "cur" if cursor else "ico", "groups": sorted({"refuse", *groups}),
            "pixelFormat": "Bgra8", "warnings": [], "outcome": "refuse", "data": data}


def plain_cases():
    cases = [case(f"ico-d{bits}", [bmp_entry(width, height, bits)], ["list-i-a"])
             for bits, width, height in ((1, 9, 7), (4, 7, 5), (8, 5, 6), (24, 6, 5))]
    cases += [
        case("ico-d32", [bmp_entry(5, 4, 32)], ["list-i-b"]),
        case("ico-d32-zero-alpha", [bmp_entry(5, 4, 32, zero_alpha=True)], ["list-i-b"]),
        case("ico-png", [png_entry(6, 5)], ["list-i-d"]),
        # The directory says 16 by 16; the bitmap header says 8 by 6 and the IHDR 24 by 20.
        case("ico-directory-size-bmp", [bmp_entry(8, 6, 8, directory=(16, 16))], ["list-i-c"]),
        case("ico-directory-size-png", [png_entry(24, 20, directory=(16, 16))], ["list-i-g"]),
        # The 256-pixel entry's directory bytes are 0 (list I (c)).
        case("ico-set", [bmp_entry(16, 16, 4), bmp_entry(32, 32, 8), bmp_entry(48, 48, 32), png_entry(256, 256)],
             ["set-16-32-48-256", "list-i-c"]),
        # Frame order: most pixels, then the higher bit depth, then directory order.
        case("ico-order", [bmp_entry(8, 8, 4), bmp_entry(12, 12, 8), bmp_entry(8, 8, 8), png_entry(12, 12),
                           bmp_entry(12, 12, 8), bmp_entry(8, 8, 24)]),
        case("cur-d1", [bmp_entry(9, 9, 1, hotspot=(4, 4))], ["list-i-a"], cursor=True),
        case("cur-d32", [bmp_entry(6, 6, 32, hotspot=(0, 5))], ["list-i-b"], cursor=True),
        case("cur-png", [png_entry(8, 8, hotspot=(7, 0))], ["list-i-d"], cursor=True),
        case("cur-set", [bmp_entry(8, 8, 8, hotspot=(1, 2)), bmp_entry(16, 16, 32, hotspot=(3, 4))], cursor=True),
        case("cur-hotspot-outside", [bmp_entry(6, 6, 8, hotspot=(200, 65535))], ["list-i-f"], cursor=True),
    ]
    return cases


def short(entry, length, pixels):
    """entry with its payload cut to length bytes and the pixels the recovery rule then gives."""
    return dict(entry, payload=entry["payload"][:length], pixels=pixels)


def damaged_cases():
    cases = []
    # The AND mask is missing. At 32 bits the stored alpha is used and nothing changes; below it the rows without
    # mask bits are opaque (list I (e)).
    entry = bmp_entry(5, 4, 32)
    cases.append(case("warn-missing-mask-d32", [short(entry, sum(entry["sizes"][:2]), entry["pixels"])],
                      ["list-i-e", "warn-truncated"], warnings=[TRUNCATED]))
    entry = bmp_entry(9, 6, 8)
    held = sum(entry["sizes"][:2]) + 2 * 4
    pixels = [[(*pixel[:3], 255) for pixel in row] for row in entry["pixels"][:4]] + entry["pixels"][4:]
    cases.append(case("warn-short-mask-d8", [short(entry, held, pixels)], ["list-i-e", "warn-truncated"],
                      warnings=[TRUNCATED]))
    # The entry ends after three of its six XOR rows: the three bottom rows are kept, the others are zero.
    entry = bmp_entry(5, 6, 32)
    pixels = [[TRANSPARENT] * 5] * 3 + entry["pixels"][3:]
    cases.append(case("warn-truncated-rows-d32", [short(entry, entry["sizes"][0] + 3 * 20, pixels)], ["warn-truncated"],
                      warnings=[TRUNCATED]))
    entry = bmp_entry(6, 6, 8)
    pixels = [[TRANSPARENT] * 6] * 3 + [[(*pixel[:3], 255) for pixel in row] for row in entry["pixels"][3:]]
    cases.append(case("warn-truncated-rows-d8", [short(entry, entry["sizes"][0] + 3 * 8, pixels)], ["warn-truncated"],
                      warnings=[TRUNCATED]))
    good = bmp_entry(8, 8, 8)
    # The second entry's header lies outside the file.
    outside = dict(bmp_entry(4, 4, 8), offset=100_000, kept=False)
    cases.append(case("warn-entry-outside", [good, outside], ["warn-truncated"], warnings=[TRUNCATED]))
    cut = png_entry(8, 8, kept=False)
    cut = dict(cut, length=len(cut["payload"]), payload=cut["payload"][:-30])
    cases.append(case("warn-truncated-png", [good, cut], ["warn-truncated"], warnings=[TRUNCATED]))
    junk = dict(bmp_entry(4, 4, 8), payload=bytes(range(1, 97)), kept=False)
    cases.append(case("warn-not-an-image", [junk, good], ["warn-corrupt-entry"], warnings=[CORRUPT_ENTRY]))
    # 1,000 entries share one PNG payload: an entry is kept while the kept entries' byte lengths, summed in directory
    # order, stay within the file's length (spec section 4).
    shared = png_entry(1, 1)
    length = 6 + 16 * 1000 + len(shared["payload"])
    count = length // len(shared["payload"])
    entries = [dict(shared, offset=6 + 16 * 1000, kept=index < count) for index in range(1000)]
    cases.append(case("warn-thousand-entries", entries, ["warn-corrupt-entry"], warnings=[CORRUPT_ENTRY] * (1000 - count),
                      data=icon_bytes(entries) + shared["payload"]))
    return cases


def refusal_cases():
    good = icon_bytes([bmp_entry(8, 8, 8)])
    truncated = png_entry(8, 8)
    truncated = dict(truncated, length=len(truncated["payload"]), payload=truncated["payload"][:-30])
    corrupt = png_entry(8, 8)
    corrupt["payload"] = png_bytes(corrupt["pixels"], corrupt_crc=True)
    return [
        refusal("refuse-cut-header", good[:4]),
        refusal("refuse-cut-directory", icon_bytes([bmp_entry(8, 8, 8)], count=2)[: 6 + 16 + 8]),
        refusal("refuse-no-entries", icon_bytes([])),
        refusal("refuse-type-3", good[:2] + b"\x03\x00" + good[4:]),
        refusal("refuse-no-usable-entry", icon_bytes([dict(bmp_entry(4, 4, 8), payload=bytes(range(1, 97)))])),
        refusal("refuse-truncated-png", icon_bytes([truncated])),
        # The IHDR reads; the IDAT's CRC is wrong, so PngCodec refuses the only frame (list I (h)).
        refusal("refuse-corrupt-png", icon_bytes([corrupt]), ["list-i-h"]),
        refusal("refuse-cursor-no-usable-entry", icon_bytes([dict(bmp_entry(4, 4, 8), payload=bytes(64))], cursor=True),
                cursor=True),
    ]


def all_cases():
    return sorted(plain_cases() + damaged_cases() + refusal_cases(), key=lambda entry: entry["id"])


def main(argv):
    parser = argparse.ArgumentParser(prog="ico_generate.py")
    parser.add_argument("--out", required=True)
    parser.add_argument("--probes", action="store_true")
    args = parser.parse_args(argv)
    if os.path.lexists(args.out):
        print(f"ico_generate.py: {args.out} exists", file=sys.stderr)
        return 1
    cases = all_cases()
    if args.probes:
        cases = [entry for entry in cases if any(group.startswith("list-") for group in entry["groups"])]
    write_cases(args.out, cases)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
