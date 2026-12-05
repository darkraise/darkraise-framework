#!/usr/bin/env python3
"""Writes the gif conformance inputs: deterministic GIF block streams with their own LZW coder, independent of the C#
encoder.

gif_generate.py --out <dir> [--probes]
gif_generate.py --out <dir> --encode-sources

Writes <dir>/<id>.gif per case and <dir>/cases.json, [{"id", "loopField": int|null, "delaysCs": [...], "frames": n,
"expect": "decode" | "refuse", "warnings": [...]}], sorted by id: the generator's own truth, the answer the spec
expects of the decoder. "loopField" is the stored NETSCAPE2.0/ANIMEXTS1.0 count the decoder reads, null without one;
"delaysCs" holds each frame's graphic control delay, 0 for a frame without one. --probes writes only the probes of
spec Decision 7 (ids d7-<row>-<what>), each isolating one row; without it the probes and the matrix groups of spec
section 6 are written. No case uses an LZW minimum code size of 1 (spec Decision 7 (g)).

--encode-sources writes the gif-encode sources of spec section 6 instead: <dir>/<name>-<k>.pam per frame (RGB_ALPHA,
MAXVAL 255), icc.icc and xmp.xml for the metadata source, and <dir>/sources.json, [{"name", "frames": [...],
"delaysMs": [...], "icc": file|null, "xmp": file|null}], file names relative to <dir>.
"""

import argparse
import json
import os
import random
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


def descriptor(x, y, width, height, table=None, interlaced=False):
    flags, data = 0x40 if interlaced else 0, b""
    if table is not None:
        data, field = table_bytes(table)
        flags |= 0x80 | field
    return b"\x2c" + b"".join(v.to_bytes(2, "little") for v in (x, y, width, height)) + bytes([flags]) + data


INTERLACE_PASSES = ((0, 8), (4, 8), (2, 4), (1, 2))


def interlace_order(indices, width, height):
    """Rows of indices, given in display order, in the order an interlaced image stores them."""
    rows = [indices[y * width : (y + 1) * width] for y in range(height)]
    return [i for start, step in INTERLACE_PASSES for y in range(start, height, step) for i in rows[y]]


def image(x, y, width, height, indices, table=None, code_size=2, sub_block=255, interlaced=False):
    """An image descriptor, its optional local table and its LZW data of indices, given in display order."""
    if interlaced:
        indices = interlace_order(indices, width, height)
    return descriptor(x, y, width, height, table, interlaced) + bytes([code_size]) + sub_blocks(
        pack(lzw_codes(indices, code_size)), sub_block)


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
                        1, [10]))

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
                    + end, 2, [10, 9]))

    # (m) where the input can end: in an extension, in a local table, before the code size, in the data.
    two = header(4, 4, RGBG) + full_green
    out.append(case("d7-m-in-extension",
                    two + gce(1, None, 10) + image(0, 0, 1, 1, [1]) + loop_block(3)[:-1], 2, [10, 10], loop=3,
                    warnings=[TRUNCATED]))
    out.append(case("d7-m-in-local-table",
                    two + gce(1, None, 10) + image(0, 0, 1, 1, [1]) + gce(1, None, 10)
                    + descriptor(0, 0, 1, 1, (RED, GREEN, BLUE, WHITE))[:15], 2, [10, 10], warnings=[TRUNCATED]))
    out.append(case("d7-m-before-code-size",
                    two + gce(1, None, 10) + descriptor(0, 0, 1, 1, (RED, GREEN, BLUE, WHITE)), 1, [10],
                    warnings=[TRUNCATED]))
    stripes = [1, 3] * 8
    blocks = sub_blocks(pack(lzw_codes(stripes, 2)), 2)
    data = gce(1, None, 10) + descriptor(0, 0, 4, 4) + b"\x02"
    out.append(case("d7-m-in-data", two + data + blocks[:3], 2, [10, 10], warnings=[TRUNCATED]))
    out.append(case("d7-m-partial-sub-block", two + data + blocks[:5], 2, [10, 10], warnings=[TRUNCATED]))
    return out


TABLE_SIZES = (2, 4, 8, 16, 32, 64, 128, 256)
INTERLACE_HEIGHTS = (1, 2, 3, 4, 5, 6, 7, 8, 9, 33)
XMP_PACKET = (b'<?xpacket begin="\xef\xbb\xbf" id="W5M0MpCehiHzreSzNTczkc9d"?>'
              b'<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">'
              b'<rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:format>image/gif'
              b'</dc:format></rdf:Description></rdf:RDF></x:xmpmeta>')
XMP_END = b'<?xpacket end="w"?>'


def distinct_colours(rng, count):
    colours, seen = [], set()
    while len(colours) < count:
        colour = (rng.randrange(256), rng.randrange(256), rng.randrange(256))
        if colour not in seen:
            seen.add(colour)
            colours.append(colour)
    return colours


def code_size_for(entries):
    """The LZW minimum code size of a table: its bits, at least 2 (code size 1 is excluded, Decision 7 (g))."""
    return max(2, (entries - 1).bit_length())


def application(identifier, payload):
    """An application extension: its identifier and authentication code, then payload, which carries its own
    sub-block lengths and terminator."""
    return bytes([0x21, 0xFF, 11]) + identifier + payload


def xmp_with_trailer():
    """The XMP packet written raw, as XMP part 3 writes it, then the magic trailer and the block terminator. Padding
    before the closing processing instruction is added until reading the bytes as sub-blocks lands on the terminator."""
    trailer = bytes([1]) + bytes(range(255, -1, -1)) + b"\x00"
    for pad in range(256):
        data = XMP_PACKET + b" " * pad + XMP_END + trailer
        at = 0
        while at < len(data) and data[at] != 0:
            at += data[at] + 1
        if at == len(data) - 1:
            return data
    raise ValueError("no padding of the XMP packet reads as sub-blocks")


def encode_xmp():
    """The metadata source's raw XMP packet: padded as xmp_with_trailer pads it, so the encoder's packet plus magic
    trailer reads as sub-blocks that land on the block terminator."""
    data = xmp_with_trailer()
    return data[: len(data) - 258]


def encode_icc():
    """A 700-byte stand-in profile: the encoder and both readers carry ICC bytes without interpreting them."""
    return bytes((i * 31 + 7) % 256 for i in range(700))


def encode_sources():
    """The gif-encode sources of spec section 6: [{"name", "width", "height", "frames": [[(r, g, b, a), ...], ...],
    "delaysMs": [...], "icc": bytes|None, "xmp": bytes|None}], seeded so every run writes the same pixels."""
    rng = random.Random(20261203)
    sources = []

    def add(name, width, height, frames, delay=0, icc=None, xmp=None):
        sources.append({"name": name, "width": width, "height": height, "frames": frames,
                        "delaysMs": [delay] * len(frames), "icc": icc, "xmp": xmp})

    def image(width, height, pixel):
        return [pixel(x, y) for y in range(height) for x in range(width)]

    palette5 = [tuple(rng.randrange(256) for _ in range(3)) + (255,) for _ in range(5)]
    palette12 = [tuple(rng.randrange(256) for _ in range(3)) + (255,) for _ in range(12)]
    add("size-1x1", 1, 1, [[(200, 40, 90, 255)]])
    add("size-7x3", 7, 3, [image(7, 3, lambda x, y: palette5[rng.randrange(5)])])
    add("size-33x65", 33, 65, [image(33, 65, lambda x, y: (0, 0, 0, 0) if (x * y) % 17 == 5 else
                                     palette12[rng.randrange(12)])])
    # A smooth photograph-like crop: gradients plus seeded noise, far more than 256 colours.
    add("photo", 64, 48, [image(64, 48, lambda x, y: (
        min(255, max(0, 40 + x * 3 + rng.randrange(-8, 9))),
        min(255, max(0, 30 + y * 4 + rng.randrange(-8, 9))),
        min(255, max(0, 200 - x - y + rng.randrange(-8, 9))), 255))])
    for count in (255, 256, 257):
        colours = distinct_colours(rng, count)
        add(f"colours-{count}", 17, 16, [image(17, 16, lambda x, y: colours[((y * 17) + x) % count] + (255,))])
    add("two-colour", 9, 7, [image(9, 7, lambda x, y: (250, 250, 250, 255) if (x + y) % 2 else (5, 5, 5, 255))])
    alphas = (0, 60, 127, 128, 200, 255)
    add("transparent", 12, 12, [image(12, 12, lambda x, y: palette5[(x + y) % 5][:3] + (alphas[(x * 5 + y) % 6],))])
    # A red sprite moving over a two-colour checker.
    add("anim-sprite", 32, 24, [image(32, 24, lambda x, y, k=k: (255, 0, 0, 255) if 2 + 6 * k <= x < 10 + 6 * k and
                                      6 <= y < 14 else (200, 200, 200, 255) if (x + y) % 2 == 0 else
                                      (40, 40, 40, 255)) for k in range(3)], 100)
    # Frame 1's changed region holds all 16 colours with one unchanged pixel: at MaxColors 16 it is drawn, not
    # skipped (spec section 5).
    sixteen = [((c * 16) % 256, 255 - (c * 16), (c * 7) % 256, 255) for c in range(16)]
    add("anim-exact-max", 8, 8, [image(8, 8, lambda x, y: sixteen[(y * 8 + x) % 16]),
                                 image(8, 8, lambda x, y: sixteen[(y * 8 + x + 1) % 16]
                                       if y * 8 + x < 24 and y * 8 + x != 20 else sixteen[(y * 8 + x) % 16])], 100)
    # Frame 1 is fully opaque and frame 2 transparent outside a square: frame 1 clears with disposal 2.
    add("anim-clearing-opaque", 16, 16, [
        image(16, 16, lambda x, y: (30, 20, 10, 255) if 4 <= x < 6 and 4 <= y < 6 else (0, 0, 0, 0)),
        image(16, 16, lambda x, y: (70, 80, 90, 255)),
        image(16, 16, lambda x, y: (3, 2, 1, 255) if 10 <= x < 14 and 10 <= y < 14 else (0, 0, 0, 0)),
        image(16, 16, lambda x, y: (3, 2, 1, 255) if 10 <= x < 14 and 10 <= y < 14 else (0, 0, 0, 0)),
    ], 100)
    # A clearing frame 0 of 256 colours: its transparent entry takes it off the exact path.
    colours = distinct_colours(rng, 256)
    add("anim-clearing-256", 16, 16, [
        image(16, 16, lambda x, y: colours[y * 16 + x] + (255,)),
        image(16, 16, lambda x, y: colours[y * 16 + x] + (255,) if x < 8 else (0, 0, 0, 0)),
    ], 100)
    add("metadata", 8, 8, [image(8, 8, lambda x, y: palette5[(x * y) % 5])], icc=encode_icc(), xmp=encode_xmp())
    return sources


def write_encode_sources(out):
    """Writes encode_sources() as PAM frames, the metadata blocks and sources.json into out."""
    listed = []
    for source in encode_sources():
        frames = []
        for k, pixels in enumerate(source["frames"]):
            name = f"{source['name']}-{k}.pam"
            header = (f"P7\nWIDTH {source['width']}\nHEIGHT {source['height']}\nDEPTH 4\nMAXVAL 255\n"
                      "TUPLTYPE RGB_ALPHA\nENDHDR\n").encode()
            with open(os.path.join(out, name), "wb") as f:
                f.write(header + bytes(v for p in pixels for v in p))
            frames.append(name)
        entry = {"name": source["name"], "frames": frames, "delaysMs": source["delaysMs"], "icc": None, "xmp": None}
        for kind, extension in (("icc", "icc"), ("xmp", "xml")):
            if source[kind] is not None:
                entry[kind] = f"{kind}.{extension}"
                with open(os.path.join(out, entry[kind]), "wb") as f:
                    f.write(source[kind])
        listed.append(entry)
    with open(os.path.join(out, "sources.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(listed, indent=2) + "\n")


def matrix():
    """The matrix groups of spec section 6, beside the probes."""
    out = []
    end = b"\x3b"

    for entries in TABLE_SIZES:
        width, height = (16, entries // 16) if entries >= 16 else (entries, 1)
        for kind in ("global", "local"):
            case_id = f"table-{kind}-{entries}"
            rng = random.Random(case_id)
            colours = distinct_colours(rng, entries)
            indices = list(range(entries))
            rng.shuffle(indices)
            size = code_size_for(entries)
            if kind == "global":
                data = header(width, height, colours) + image(0, 0, width, height, indices, code_size=size)
            else:
                data = header(width, height, (WHITE, BLACK)) + image(0, 0, width, height, indices, table=colours,
                                                                     code_size=size)
            out.append(case(case_id, data + end, 1, [0]))

    for height in INTERLACE_HEIGHTS:
        for kind in ("seq", "interlace"):
            case_id = f"{kind}-h{height}"
            rng = random.Random(case_id)
            indices = [rng.randrange(4) for _ in range(5 * height)]
            out.append(case(case_id, header(5, height, RGBG)
                            + image(0, 0, 5, height, indices, interlaced=kind == "interlace") + end, 1, [0]))

    for first in range(8):
        for second in range(8):
            for flag in (0, 1):
                case_id = f"dispose-{first}-{second}-t{flag}"
                rng = random.Random(case_id)
                transparent = 3 if flag else None
                data = (header(8, 8, RGBG) + gce(0, None, 5) + image(0, 0, 8, 8, [rng.randrange(3) for _ in range(64)])
                        + gce(first, transparent, 5) + image(1, 1, 5, 4, [rng.randrange(4) for _ in range(20)])
                        + gce(second, transparent, 5) + image(3, 2, 4, 5, [rng.randrange(4) for _ in range(20)])
                        + gce(0, None, 5) + image(0, 0, 1, 1, [1]) + end)
                out.append(case(case_id, data, 4, [5, 5, 5, 5]))

    def two_frames(case_id, second, screen=(8, 8)):
        rng = random.Random(case_id)
        width, height = screen
        first = gce(1, None, 10) + image(0, 0, width, height, [rng.randrange(4) for _ in range(width * height)])
        return case(case_id, header(width, height, RGBG) + first + second + end, 2, [10, 10])

    for corner, (x, y) in (("tl", (0, 0)), ("tr", (5, 0)), ("bl", (0, 5)), ("br", (5, 5))):
        rng = random.Random(f"region-edge-{corner}")
        out.append(two_frames(f"region-edge-{corner}",
                              gce(1, None, 10) + image(x, y, 3, 3, [rng.randrange(4) for _ in range(9)])))
    out.append(case("region-1x1", header(1, 1, RGBG) + image(0, 0, 1, 1, [2]) + end, 1, [0]))
    rng = random.Random("outside")
    out.append(two_frames("outside-partly", gce(1, None, 10) + image(6, 5, 4, 4, [rng.randrange(4) for _ in range(16)])))
    out.append(two_frames("outside-wholly", gce(1, None, 10) + image(9, 3, 2, 2, [1, 2, 3, 0])))

    rng = random.Random("codesize-growth-12")
    colours = distinct_colours(rng, 256)
    indices = [rng.randrange(256) for _ in range(48 * 48)]
    codes = lzw_codes(indices, 8)
    if max(width for _, width in codes) != 12 or sum(code == 256 for code, _ in codes) != 1:
        raise ValueError("codesize-growth-12 must reach 12-bit codes with no clear after the first")
    out.append(case("codesize-growth-12", header(48, 48, colours) + descriptor(0, 0, 48, 48) + b"\x08"
                    + sub_blocks(pack(codes)) + end, 1, [0]))

    rng = random.Random("clear-mid")
    halves = [rng.randrange(4) for _ in range(32)], [rng.randrange(4) for _ in range(32)]
    first_codes = lzw_codes(halves[0], 2)
    codes = first_codes[:-1] + [(4, first_codes[-1][1])] + lzw_codes(halves[1], 2)[1:]
    out.append(case("clear-mid", header(16, 4, RGBG) + descriptor(0, 0, 16, 4) + b"\x02" + sub_blocks(pack(codes))
                    + end, 1, [0]))
    rng = random.Random("no-leading-clear")
    codes = lzw_codes([rng.randrange(4) for _ in range(24)], 2)[1:]
    out.append(case("no-leading-clear", header(6, 4, RGBG) + descriptor(0, 0, 6, 4) + b"\x02"
                    + sub_blocks(pack(codes)) + end, 1, [0]))

    rng = random.Random("version")
    still = [rng.randrange(4) for _ in range(12)]
    out.append(case("version-87a", header(4, 3, RGBG, version=b"87a") + image(0, 0, 4, 3, still) + end, 1, [0]))
    out.append(case("version-89a", header(4, 3, RGBG) + image(0, 0, 4, 3, still) + end, 1, [0]))

    def animation(case_id, delays, loop=None):
        rng = random.Random(case_id)
        data = header(4, 4, RGBG) + (loop_block(loop) if loop is not None else b"")
        for delay in delays:
            data += gce(1, None, delay) + image(0, 0, 4, 4, [rng.randrange(4) for _ in range(16)])
        return case(case_id, data + end, len(delays), delays, loop=loop)

    out.append(animation("loop-none", [10, 10]))
    out.append(animation("loop-0", [10, 10], 0))
    out.append(animation("loop-3", [10, 10], 3))
    for delay in (0, 1, 65535):
        out.append(animation(f"delay-{delay}", [delay, delay]))

    rng = random.Random("metadata")
    pixels = [rng.randrange(4) for _ in range(16)]
    picture = image(0, 0, 4, 4, pixels) + end
    out.append(case("xmp-trailer", header(4, 4, RGBG) + application(b"XMP DataXMP", xmp_with_trailer()) + picture, 1,
                    [0]))
    out.append(case("xmp-no-trailer", header(4, 4, RGBG)
                    + application(b"XMP DataXMP", sub_blocks(XMP_PACKET + XMP_END)) + picture, 1, [0]))
    profile = bytes(rng.randrange(256) for _ in range(600))
    out.append(case("icc", header(4, 4, RGBG) + application(b"ICCRGBG1012", sub_blocks(profile)) + picture, 1, [0]))

    rng = random.Random("warn")
    stripes = [rng.randrange(4) for _ in range(64)]
    cut = sub_blocks(pack(lzw_codes(stripes, 2)), 4)
    out.append(case("warn-truncated", header(8, 8, RGBG) + gce(1, None, 10) + image(0, 0, 8, 8, fill(2, 64))
                    + gce(1, None, 10) + descriptor(0, 0, 8, 8) + b"\x02" + cut[:12], 2,
                    [10, 10], warnings=[TRUNCATED]))
    invalid = pack([(c, 3) for c in (4, 1, 2, 3, 7)] + [(5, 3)])
    out.append(case("warn-corrupt-frame-data", header(8, 8, RGBG) + gce(1, None, 10) + image(0, 0, 8, 8, fill(2, 64))
                    + gce(1, None, 10) + descriptor(2, 2, 4, 4) + b"\x02" + sub_blocks(invalid)
                    + gce(1, None, 10) + image(0, 0, 2, 1, [3, 1]) + end, 3, [10, 10, 10], warnings=[CORRUPT]))
    out.append(case("warn-unknown-block", header(4, 4, RGBG) + gce(1, None, 10) + image(0, 0, 4, 4, fill(1, 16))
                    + gce(1, None, 10) + image(1, 1, 2, 2, fill(3, 4)) + bytes([0x77, 1, 0xAA, 0])
                    + gce(1, None, 10) + image(0, 0, 1, 1, [2]) + end, 2, [10, 10], warnings=[UNKNOWN]))

    out.append(case("refuse-no-frame", header(4, 4, RGBG) + end, 0, [], expect="refuse"))
    out.append(case("refuse-screen-cut", b"GIF89a\x04\x00\x04", 0, [], expect="refuse"))
    return out


def main(argv):
    parser = argparse.ArgumentParser(prog="gif_generate.py")
    parser.add_argument("--out", required=True)
    parser.add_argument("--probes", action="store_true")
    parser.add_argument("--encode-sources", action="store_true")
    args = parser.parse_args(argv)
    os.makedirs(args.out, exist_ok=True)
    if args.encode_sources:
        write_encode_sources(args.out)
        return 0
    entries = []
    cases = probes() if args.probes else probes() + matrix()
    if len({c[0] for c in cases}) != len(cases):
        raise ValueError("duplicate case id")
    for case_id, data, entry in sorted(cases, key=lambda c: c[0]):
        with open(os.path.join(args.out, f"{case_id}.gif"), "wb") as f:
            f.write(data)
        entries.append(entry)
    with open(os.path.join(args.out, "cases.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(entries, indent=2) + "\n")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
