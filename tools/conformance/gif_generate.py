#!/usr/bin/env python3
"""Writes the gif conformance inputs: deterministic GIF block streams with their own LZW coder, independent of the C#
encoder.

gif_generate.py --out <dir> [--probes]

Writes <dir>/<id>.gif per case and <dir>/cases.json, [{"id", "loopField": int|null, "delaysCs": [...], "frames": n,
"expect": "decode" | "refuse", "warnings": [...]}], sorted by id: the generator's own truth, the answer the spec
expects of the decoder. "loopField" is the stored NETSCAPE2.0/ANIMEXTS1.0 count the decoder reads, null without one;
"delaysCs" holds each frame's graphic control delay, 0 for a frame without one. --probes writes only the probes of
spec Decision 7 (ids d7-<row>-<what>), each isolating one row.
"""

import argparse
import json
import os
import sys

BLACK, RED, GREEN, BLUE, WHITE = (0, 0, 0), (255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 255)
RGBG = (BLACK, RED, GREEN, BLUE)
CORRUPT, TRUNCATED, UNKNOWN = "gif.corrupt-frame-data", "gif.truncated", "gif.unknown-block"


def lzw_codes(indices, minimum_code_size):
    """GIF LZW of indices as (code, width) pairs: a leading clear, a clear whenever the table is full, the end code.
    The width grows as giflib's encoder grows it: after a code whose table entry index reaches 2^width."""
    clear = 1 << minimum_code_size
    end = clear + 1
    width = minimum_code_size + 1
    codes = [(clear, width)]
    table, next_code = {}, end + 1
    prefix = None
    for index in indices:
        if prefix is None:
            prefix = index
            continue
        key = (prefix, index)
        if key in table:
            prefix = table[key]
            continue
        codes.append((prefix, width))
        if next_code >= 1 << width and width < 12:
            width += 1
        if next_code >= 4095:
            codes.append((clear, width))
            table, next_code, width = {}, end + 1, minimum_code_size + 1
        else:
            table[key] = next_code
            next_code += 1
        prefix = index
    if prefix is not None:
        codes.append((prefix, width))
        if next_code >= 1 << width and width < 12:
            width += 1
    codes.append((end, width))
    return codes


def pack(codes):
    """Codes packed least significant bit first."""
    value, bits = 0, 0
    for code, width in codes:
        value |= (code & ((1 << width) - 1)) << bits
        bits += width
    return value.to_bytes((bits + 7) // 8, "little")


def sub_blocks(data, size=255, terminate=True):
    out = bytearray()
    for at in range(0, len(data), size):
        chunk = data[at : at + size]
        out += bytes([len(chunk)]) + chunk
    return bytes(out) + (b"\x00" if terminate else b"")


def table_bytes(colours):
    """A colour table padded with black to the next power of two (at least 2), and its size field."""
    entries = 2
    field = 0
    while entries < len(colours):
        entries *= 2
        field += 1
    padded = list(colours) + [BLACK] * (entries - len(colours))
    return bytes(c for colour in padded for c in colour), field


def header(width, height, table=None, background=0, version=b"89a"):
    flags = 0
    data = b""
    if table is not None:
        data, field = table_bytes(table)
        flags = 0x80 | (field << 4) | field
    screen = width.to_bytes(2, "little") + height.to_bytes(2, "little") + bytes([flags, background, 0])
    return b"GIF" + version + screen + data


def gce(disposal=0, transparent=None, delay=0):
    flags = (disposal & 7) << 2 | (1 if transparent is not None else 0)
    return bytes([0x21, 0xF9, 4, flags]) + delay.to_bytes(2, "little") + bytes([transparent or 0, 0])


def loop_block(count, identifier=b"NETSCAPE2.0"):
    return bytes([0x21, 0xFF, 11]) + identifier + bytes([3, 1]) + count.to_bytes(2, "little") + b"\x00"


def descriptor(x, y, width, height, table=None):
    flags, data = 0, b""
    if table is not None:
        data, field = table_bytes(table)
        flags = 0x80 | field
    return b"\x2c" + b"".join(v.to_bytes(2, "little") for v in (x, y, width, height)) + bytes([flags]) + data


def image(x, y, width, height, indices, table=None, code_size=2, sub_block=255):
    """An image descriptor, its optional local table and its LZW data of indices."""
    return descriptor(x, y, width, height, table) + bytes([code_size]) + sub_blocks(pack(lzw_codes(indices, code_size)),
                                                                                    sub_block)


def literal_data(indices, code_size):
    """Data sub-blocks that send a clear code before every index, so the code width never grows."""
    clear, width = 1 << code_size, code_size + 1
    codes = [(c, width) for index in indices for c in (clear, index)] + [(clear + 1, width)]
    return sub_blocks(pack(codes))


def case(case_id, data, frames, delays, loop=None, expect="decode", warnings=()):
    return case_id, data, {"id": case_id, "loopField": loop, "delaysCs": list(delays), "frames": frames,
                           "expect": expect, "warnings": list(warnings)}


def fill(colour_index, count):
    return [colour_index] * count


def probes():
    """The probes of spec Decision 7, one row each."""
    out = []
    end = b"\x3b"
    full_green = gce(1, None, 10) + image(0, 0, 4, 4, fill(2, 16))

    # (a) dispose to background: by the disposed frame's transparency flag and whether a global table exists.
    out.append(case("d7-a-notrans-global",
                    header(4, 4, RGBG, background=3) + gce(2, None, 10) + image(0, 0, 4, 4, fill(1, 16))
                    + gce(1, None, 10) + image(0, 0, 1, 1, [2]) + end, 2, [10, 10]))
    out.append(case("d7-a-notrans-noglobal",
                    header(4, 4) + gce(2, None, 10) + image(0, 0, 4, 4, fill(0, 16), table=(RED, GREEN))
                    + gce(1, None, 10) + image(0, 0, 1, 1, [1], table=(RED, GREEN)) + end, 2, [10, 10]))
    out.append(case("d7-a-trans",
                    header(4, 4, RGBG, background=3) + gce(2, 0, 10) + image(0, 0, 4, 4, fill(1, 16))
                    + gce(1, None, 10) + image(0, 0, 1, 1, [2]) + end, 2, [10, 10]))

    # (b) restore to previous on the first frame, and disposal values 4-7.
    out.append(case("d7-b-previous-first",
                    header(4, 4, RGBG) + gce(3, None, 10) + image(0, 0, 4, 4, fill(1, 16))
                    + gce(1, None, 10) + image(0, 0, 1, 1, [2]) + end, 2, [10, 10]))
    for disposal in (4, 5, 6, 7):
        out.append(case(f"d7-b-disposal-{disposal}",
                        header(4, 4, RGBG) + full_green + gce(disposal, None, 10) + image(1, 1, 2, 2, fill(1, 4))
                        + gce(1, None, 10) + image(0, 0, 1, 1, [3]) + end, 3, [10, 10, 10]))

    # (c) a logical screen with a zero side, or tiny.
    first = gce(1, None, 10) + image(1, 1, 3, 2, fill(1, 6))
    second = gce(1, None, 10) + image(0, 0, 1, 1, [2])
    out.append(case("d7-c-zero-width", header(0, 8, RGBG) + first + second + end, 2, [10, 10]))
    out.append(case("d7-c-zero-height", header(8, 0, RGBG) + first + second + end, 2, [10, 10]))
    out.append(case("d7-c-tiny-screen",
                    header(1, 1, RGBG) + gce(1, None, 10) + image(0, 0, 3, 2, fill(1, 6)) + second + end, 2,
                    [10, 10]))

    # (d1) a first frame outside the logical screen; an 87a file whose first frame is not the screen.
    out.append(case("d7-d1-first-outside",
                    header(4, 4, RGBG) + gce(1, None, 10) + image(2, 2, 3, 3, fill(1, 9)) + second + end, 2,
                    [10, 10]))
    out.append(case("d7-d1-87a-not-screen",
                    header(6, 6, RGBG, version=b"87a") + image(1, 1, 2, 2, fill(1, 4)) + image(3, 3, 3, 3, fill(2, 9))
                    + end, 2, [0, 0]))

    # (d2) a later frame outside the canvas; (d3) a frame with a zero side.
    out.append(case("d7-d2-later-outside",
                    header(4, 4, RGBG) + full_green + gce(1, None, 10) + image(2, 2, 3, 3, fill(1, 9)) + end, 2,
                    [10, 10]))
    out.append(case("d7-d3-zero-side",
                    header(4, 4, RGBG) + full_green + gce(1, None, 10) + image(1, 1, 0, 3, fill(1, 3))
                    + gce(1, None, 10) + image(0, 0, 1, 1, [3]) + end, 3, [10, 10, 10]))

    # (e) a frame with no colour table at all.
    out.append(case("d7-e-no-table", header(4, 1) + gce(1, None, 10) + image(0, 0, 4, 1, [0, 1, 2, 3])
                    + gce(1, None, 10) + image(0, 0, 1, 1, [1]) + end, 2, [10, 10]))

    # (f) indices past the table: the global table, then a local table smaller than the one before it.
    out.append(case("d7-f-index-past",
                    header(4, 1, (RED, GREEN)) + gce(1, None, 10) + image(0, 0, 4, 1, [0, 1, 2, 3])
                    + gce(1, None, 10) + image(0, 0, 4, 1, [0, 1, 2, 3], table=(BLUE, BLACK, WHITE, (10, 20, 30)))
                    + gce(1, None, 10) + image(0, 0, 4, 1, [3, 2, 1, 0], table=(RED, GREEN)) + end, 3, [10, 10, 10]))
    out.append(case("d7-f-transparent-past",
                    header(4, 1, (RED, GREEN)) + gce(1, None, 10) + image(0, 0, 4, 1, [0, 1, 0, 1])
                    + gce(1, 7, 10) + image(0, 0, 4, 1, [7, 7, 1, 0], code_size=3) + end, 2, [10, 10]))

    # (g) LZW minimum code sizes outside 1-8, on the middle frame of three.
    def code_size_case(size):
        if size == 0:
            data = bytes([0]) + literal_data(fill(0, 4), 0)
        elif size <= 11:
            data = bytes([size]) + sub_blocks(pack(lzw_codes(fill(3, 4), size)))
        else:
            data = bytes([size]) + sub_blocks(bytes([0x55, 0xAA, 0x55]))
        return case(f"d7-g-code-size-{size}",
                    header(4, 4, RGBG) + full_green + gce(1, None, 10) + descriptor(1, 1, 2, 2) + data
                    + gce(1, None, 10) + image(0, 0, 1, 1, [1]) + end, 3, [10, 10, 10], warnings=[CORRUPT])

    for size in (0, 9, 10, 11, 12, 255):
        out.append(code_size_case(size))

    # (h) an LZW stream ending early, an invalid code, data past the end code and past the region.
    out.append(case("d7-h-early-end",
                    header(4, 4, RGBG) + full_green + gce(1, None, 10) + image(0, 0, 4, 4, fill(1, 6)) + end, 2,
                    [10, 10], warnings=[CORRUPT]))
    invalid = pack([(c, 3) for c in (4, 1, 4, 1, 4, 1, 4, 1, 7)] + [(5, 3)])
    out.append(case("d7-h-invalid-code",
                    header(4, 4, RGBG) + full_green + gce(1, None, 10) + descriptor(0, 0, 4, 4) + b"\x02"
                    + sub_blocks(invalid) + end, 2, [10, 10], warnings=[CORRUPT]))
    past = sub_blocks(pack(lzw_codes(fill(1, 8), 2)), terminate=False) + bytes([3, 0xAA, 0xBB, 0xCC, 0])
    out.append(case("d7-h-data-past-end",
                    header(4, 4, RGBG) + full_green + gce(1, None, 10) + descriptor(0, 0, 2, 2) + b"\x02" + past
                    + end, 2, [10, 10]))

    # (i) versions other than 87a and 89a.
    for version in ("88a", "90a"):
        out.append(case(f"d7-i-version-{version}", header(4, 4, RGBG, version=version.encode()) + full_green + end,
                        0, [], expect="refuse"))

    # (j) an unknown block introducer between two frames.
    out.append(case("d7-j-unknown-block",
                    header(4, 4, RGBG) + full_green + bytes([0x99, 2, 0xAA, 0xBB, 0]) + gce(1, None, 10)
                    + image(0, 0, 1, 1, [1]) + end, 1, [10], warnings=[UNKNOWN]))

    # (k) loop counts; the third frame has no graphic control extension.
    def loop_case(case_id, count, identifier):
        return case(case_id,
                    header(4, 4, RGBG) + loop_block(count, identifier) + gce(1, None, 7)
                    + image(0, 0, 4, 4, fill(2, 16)) + gce(1, None, 0) + image(0, 0, 1, 1, [1])
                    + image(1, 1, 1, 1, [3]) + end, 3, [7, 0, 0],
                    loop=count)

    out.append(loop_case("d7-k-netscape-0", 0, b"NETSCAPE2.0"))
    out.append(loop_case("d7-k-netscape-1", 1, b"NETSCAPE2.0"))
    out.append(loop_case("d7-k-netscape-3", 3, b"NETSCAPE2.0"))
    out.append(loop_case("d7-k-animexts-3", 3, b"ANIMEXTS1.0"))

    # (l) graphic control extensions with no image after them, and a plain-text extension.
    out.append(case("d7-l-gce-no-image",
                    header(4, 4, RGBG) + full_green + gce(2, 1, 9) + gce(1, None, 3) + image(1, 1, 2, 2, fill(1, 4))
                    + gce(2, 0, 9) + end, 2, [10, 3]))
    plain_text = bytes([0x21, 0x01, 12]) + bytes(12) + bytes([2]) + b"Hi" + b"\x00"
    out.append(case("d7-l-plain-text",
                    header(4, 4, RGBG) + full_green + gce(1, 2, 9) + plain_text + image(0, 0, 4, 1, [1, 2, 1, 2])
                    + end, 2, [10, 0]))

    # (m) where the input can end: in an extension, in a local table, before the code size, in the data.
    two = header(4, 4, RGBG) + full_green
    out.append(case("d7-m-in-extension",
                    two + gce(1, None, 10) + image(0, 0, 1, 1, [1]) + loop_block(3)[:-1], 2, [10, 10],
                    warnings=[TRUNCATED]))
    out.append(case("d7-m-in-local-table",
                    two + gce(1, None, 10) + image(0, 0, 1, 1, [1]) + gce(1, None, 10)
                    + descriptor(0, 0, 1, 1, (RED, GREEN, BLUE, WHITE))[:15], 2, [10, 10], warnings=[TRUNCATED]))
    out.append(case("d7-m-before-code-size",
                    two + gce(1, None, 10) + descriptor(0, 0, 1, 1, (RED, GREEN, BLUE, WHITE)), 2, [10, 10],
                    warnings=[TRUNCATED]))
    stripes = [1, 3] * 8
    blocks = sub_blocks(pack(lzw_codes(stripes, 2)), 2)
    data = gce(1, None, 10) + descriptor(0, 0, 4, 4) + b"\x02"
    out.append(case("d7-m-in-data", two + data + blocks[:3], 2, [10, 10], warnings=[TRUNCATED]))
    out.append(case("d7-m-partial-sub-block", two + data + blocks[:5], 2, [10, 10], warnings=[TRUNCATED]))
    return out


def main(argv):
    parser = argparse.ArgumentParser(prog="gif_generate.py")
    parser.add_argument("--out", required=True)
    parser.add_argument("--probes", action="store_true")
    args = parser.parse_args(argv)
    os.makedirs(args.out, exist_ok=True)
    entries = []
    for case_id, data, entry in sorted(probes(), key=lambda c: c[0]):
        with open(os.path.join(args.out, f"{case_id}.gif"), "wb") as f:
            f.write(data)
        entries.append(entry)
    with open(os.path.join(args.out, "cases.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(entries, indent=2) + "\n")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
