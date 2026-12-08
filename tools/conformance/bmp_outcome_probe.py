#!/usr/bin/env python3
"""The BMP files today's tests decode, with the outcome the new rules give each (spec Decision 3).

    bmp_outcome_probe.py --out <dir>
        writes every TABLE file as <name>.bmp, the outcome list B and Decision 4 give it as <name>.new.pam (8-bit
        RGBA) or <name>.new.txt (the exception, then the reason), and index.json.
    bmp_outcome_probe.py --changes <dir> [--reference-tool <bmp_reference>]
        reads <name>.today.pam or <name>.today.txt beside each file, runs bmp_reference (libnsbmp) on it, and
        rewrites bmp_outcome_changes.json: one entry per file whose outcome today differs from the new one. An
        entry already in the file keeps its ruling. The .today files held the old decoder's outcome, written by a
        C# fact that was deleted with that decoder, so this mode now only replays a directory kept from then.

TABLE holds one row per decoding test of BmpCodecTests (each InlineData row, and each file of a fact that builds
several, is its own variant) and per variant of BmpWicParityTests. build, rows and palette are BmpFixture's,
byte for byte; the new outcome is computed here, from the format's layout and the record of list B.
"""
import argparse
import json
import os
import struct
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from bmp_generate import widen  # noqa: E402

CHANGES = os.path.join(HERE, "bmp_outcome_changes.json")
MAX_SIDE, MAX_PIXELS = 65_535, 268_435_456
BGRA = (0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000)
RGB565 = (0xF800, 0x07E0, 0x001F)
W, H = 5, 3
WIC = "EveryVariantWicAccepts_DecodesAsWicDecodesIt"
MANAGED_ONLY = "TheFiftyTwoByteHeader_AndAPaletteCutShort_OpenOnlyInTheManagedReader"


def build(header, width, height, bits, compression, pixels, palette=b"", masks=None, colors_used=0):
    """BmpFixture.Build."""
    masks_after = len(masks) * 4 if header == 40 and masks is not None else 0
    offset = 14 + header + masks_after + len(palette)
    data = bytearray(offset + len(pixels))
    data[0:2] = b"BM"
    struct.pack_into("<i", data, 2, len(data))
    struct.pack_into("<i", data, 10, offset)
    struct.pack_into("<i", data, 14, header)
    if header == 12:
        struct.pack_into("<HHHH", data, 18, width & 0xFFFF, height & 0xFFFF, 1, bits)
    else:
        struct.pack_into("<iiHHii", data, 18, width, height, 1, bits, compression, len(pixels))
        struct.pack_into("<i", data, 46, colors_used)
        if masks is not None:
            fit = len(masks) if header == 40 else min(len(masks), (header - 40) // 4)
            for i in range(fit):
                struct.pack_into("<I", data, 54 + i * 4, masks[i])
    data[14 + header + masks_after:14 + header + masks_after + len(palette)] = palette
    data[offset:] = pixels
    return bytes(data)


def rows(width, height, bits, value_at, top_down=False):
    """BmpFixture.Rows: value_at(x, y) with y = 0 at the top."""
    stride = (width * bits + 31) // 32 * 4
    data = bytearray(stride * height)
    for y in range(height):
        start = (y if top_down else height - 1 - y) * stride
        for x in range(width):
            value = value_at(x, y) & 0xFFFFFFFF
            if bits <= 8:
                bit = x * bits
                data[start + bit // 8] |= (value << (8 - bits - bit % 8)) & 0xFF
            elif bits == 16:
                struct.pack_into("<H", data, start + x * 2, value & 0xFFFF)
            elif bits == 24:
                data[start + x * 3:start + x * 3 + 3] = bytes((value & 0xFF, (value >> 8) & 0xFF, (value >> 16) & 0xFF))
            else:
                struct.pack_into("<I", data, start + x * 4, value)
    return bytes(data)


def palette(entries, entry_size):
    """BmpFixture.Palette."""
    data = bytearray(entries * entry_size)
    for i in range(entries):
        data[i * entry_size:i * entry_size + 3] = bytes(((i * 29 + 3) & 0xFF, (i * 53 + 7) & 0xFF, (i * 97 + 1) & 0xFF))
        if entry_size == 4:
            data[i * entry_size + 3] = 0x5A
    return bytes(data)


def patched(data, offset, value):
    copy = bytearray(data)
    struct.pack_into("<i", copy, offset, value)
    return bytes(copy)


def colour24(x, y):
    return (x * 0x0A0B0C + y * 0x030507 + 0x102030) & 0xFFFFFF


def colour32(x, y):
    return ((x * 0x01030507 + y * 0x0B0D1113) & 0xFFFFFFFF) | 0x10000000


def index(bits):
    return lambda x, y: (x * 7 + y * 13 + 5) % (1 << bits)


def codec_rows():
    """The files of BmpCodecTests: (test, variant, bytes)."""
    valid = build(40, W, H, 24, 0, rows(W, H, 24, colour24))
    rows32 = rows(W, H, 32, colour32)
    full = palette(256, 4)
    rle8 = bytes([3, 2, 0, 4, 9, 8, 7, 6, 0, 0, 2, 5, 0, 2, 2, 1, 4, 3, 0, 1])
    rle4 = bytes([5, 0x12, 0, 3, 0x45, 0x60, 0, 0, 0, 2, 3, 0, 6, 0x9A, 0, 1])
    tall = bytes([2, 4, 0, 0, 0, 2, 0, 255, 0, 2, 0, 87, 1, 6, 0, 0, 0, 2, 1, 0, 1, 7,
                  0, 2, 0, 168, 1, 8, 0, 0, 0, 2, 0, 86, 3, 9, 0, 1])
    words555 = [(16 << 10) | (1 << 5) | 31, 0x7FFF, 0x0000]
    words565 = [(31 << 11) | (32 << 5), 63 << 5]
    out = [("Decode_ReportsBgra8_AndNoOrientation", None, valid)]
    for header, top_down in ((40, False), (40, True), (12, False), (108, False), (124, True)):
        out.append(("Decode_24Bit_ReadsRowsInEitherOrder", f"({header}, {str(top_down).lower()})",
                    build(header, W, -H if top_down else H, 24, 0, rows(W, H, 24, colour24, top_down))))
    out.append(("Decode_24Bit_NeedsNoPaddingAfterTheLastRow", None, valid[:-1]))
    for header in (40, 108, 124):
        out.append(("Decode_32BitRgb_IgnoresTheFourthByte", f"({header})",
                    build(header, W, H, 32, 0, rows32, masks=None if header == 40 else BGRA)))
    for header, alpha in ((108, True), (124, True), (56, False), (52, False), (40, False)):
        out.append(("Decode_32BitBitfields_HonoursAlphaOnlyWithAV4OrV5Header", f"({header}, {str(alpha).lower()})",
                    build(header, W, H, 32, 3, rows32, masks=BGRA)))
    for variant, masks in (("swapped", (0x000000FF, 0x0000FF00, 0x00FF0000, 0xFF000000)),
                           ("narrowAlpha", (0x00FF0000, 0x0000FF00, 0x000000FF, 0x7F000000)),
                           ("tenBit", (0x3FF00000, 0x000FFC00, 0x000003FF, 0xC0000000))):
        out.append(("Decode_32BitBitfields_WithOtherMasks_ReadsOpaque", variant, build(108, W, H, 32, 3, rows32, masks=masks)))
    out.append(("Decode_16BitRgb_Is555_WidenedByBitReplication", None,
                build(40, 3, 1, 16, 0, rows(3, 1, 16, lambda x, y: words555[x]))))
    out.append(("Decode_16BitBitfields_Reads565", None,
                build(40, 2, 1, 16, 3, rows(2, 1, 16, lambda x, y: words565[x]), masks=RGB565)))
    out.append(("Decode_16BitBitfields_4444_ReadsOpaque", None,
                build(108, 1, 1, 16, 3, rows(1, 1, 16, lambda x, y: 0x3A50), masks=(0x0F00, 0x00F0, 0x000F, 0xF000))))
    for bits, header in ((1, 40), (4, 40), (8, 40), (1, 12), (4, 12), (8, 12), (8, 124)):
        out.append(("Decode_Indexed_LooksUpThePalette", f"({bits}, {header})",
                    build(header, W, H, bits, 0, rows(W, H, bits, index(bits)), palette(1 << bits, 3 if header == 12 else 4))))
    indexed8 = rows(W, H, 8, index(8))
    out.append(("Decode_AnIndexPastADeclaredShortPalette_IsOpaqueBlack", None,
                build(40, W, H, 8, 0, indexed8, palette(10, 4), colors_used=10)))
    out.append(("Decode_APaletteCutShortByThePixelOffset_KeepsWhatFits", None, build(40, W, H, 8, 0, indexed8, palette(4, 4))))
    out.append(("Decode_Rle8_PaintsRunsAbsoluteRunsAndJumps_AndLeavesTheRestTransparent", None, build(40, 13, 7, 8, 1, rle8, full)))
    out.append(("Decode_Rle4_AlternatesNibbles", None, build(40, 13, 7, 4, 2, rle4, palette(16, 4))))
    for variant, stream in (("overrun", [9, 1, 0, 1]), ("cut", [2, 7, 0, 4, 9])):
        out.append(("Decode_Rle8_DropsWritesPastTheRow_AndStopsWhereAStreamEnds", variant,
                    build(40, 4, 2, 8, 1, bytes(stream), full)))
    out.append(("Decode_ATallRle8_WritesBandByBand", None, build(40, 3, 600, 8, 1, tall, full)))
    out.append(("Decode_ATallImage_CrossesBands", None, build(40, 3, 600, 24, 0, rows(3, 600, 24, colour24))))
    for variant, data in (("empty", b""), ("valid[..25]", valid[:25]), ("first byte X", b"X" + valid[1:])):
        out.append(("Decode_NotABmp_IsMalformed", variant, data))
    for variant, data in (("header size 16", patched(valid, 14, 16)), ("header size 64", patched(valid, 14, 64)),
                          ("header size 124", patched(build(40, 1, 1, 24, 0, bytes(4)), 14, 124))):
        out.append(("Decode_AnUnsupportedOrTruncatedHeader_IsMalformed", variant, data))
    for variant, data in (("width 0", patched(valid, 18, 0)), ("width -5", patched(valid, 18, -W)),
                          ("height 0", patched(valid, 22, 0)), ("height int.MinValue", patched(valid, 22, -2 ** 31))):
        out.append(("Decode_AnInvalidSize_IsMalformed", variant, data))
    for header, bits, compression, name in ((40, 2, 0, "BiRgb"), (40, 48, 0, "BiRgb"), (12, 16, 0, "BiRgb"),
                                            (40, 24, 3, "BiBitfields"), (40, 8, 3, "BiBitfields"), (40, 4, 1, "BiRle8"),
                                            (40, 8, 2, "BiRle4"), (40, 24, 4, "4"), (40, 32, 6, "6")):
        out.append(("Decode_ABitCountTheCompressionCannotHave_IsMalformed", f"({header}, {bits}, {name})",
                    build(header, W, H, bits, compression, bytes(4096), palette(16, 4))))
    out.append(("Decode_TopDownRle_IsMalformed", None, build(40, 4, -2, 8, 1, bytes([2, 7, 0, 1]), full)))
    bitfields = build(40, 1, 1, 32, 3, bytes(4), masks=BGRA[:3])
    for variant, data in (("valid[..^2]", valid[:-2]), ("pixel offset past the end", patched(valid, 10, len(valid) + 1)),
                          ("bitfields[..60]", bitfields[:60])):
        out.append(("Decode_TruncatedPixelsOrMasks_IsMalformed", variant, data))
    # Probed under the default limits; the test lifts them to reach the tile sink's own check.
    out.append(("Decode_ADeclaredSizeOverTheLimits_IsRefusedByTheSink", None,
                build(40, 100_000, 100_000, 8, 1, bytes([0, 1]), full)))
    out.append(("Decode_WhenCancelled_Throws", None, valid))
    for width, height in ((70_000, 1), (1, 70_000), (17_000, 17_000)):
        out.append(("DeclaredSizeOverTheLimits_FailsBeforeAllocating", f"({width:_}, {height:_})",
                    build(40, width, height, 24, 0, b"")))
    out.append(("Region_EqualsTheSameRectangleOfAFullDecode", "bottom-up 24-bit",
                build(40, 37, 29, 24, 0, rows(37, 29, 24, colour24))))
    out.append(("Region_EqualsTheSameRectangleOfAFullDecode", "top-down 32-bit",
                build(40, 37, -29, 32, 0, rows(37, 29, 32, colour32, True))))
    words = rows(W, H, 16, lambda x, y: x + y)
    kinds = {
        "1-bit palette": build(40, W, H, 1, 0, rows(W, H, 1, index(1)), palette(2, 4)),
        "4-bit palette": build(40, W, H, 4, 0, rows(W, H, 4, index(4)), palette(16, 4)),
        "8-bit palette": build(40, W, H, 8, 0, indexed8, full),
        "24-bit": valid,
        "32-bit": build(40, W, H, 32, 0, rows32),
        "16-bit": build(40, W, H, 16, 0, words),
        "16-bit 5-6-5 bitfields": build(40, W, H, 16, 3, words, masks=RGB565),
        "32-bit 10-10-10 bitfields": build(40, W, H, 32, 3, rows32, masks=(0x3FF00000, 0x000FFC00, 0x000003FF)),
        "zero bitfields": build(40, W, H, 32, 3, rows32, masks=(0, 0, 0)),
        "RLE4": build(40, W, H, 4, 2, bytes([0, 1]), palette(16, 4)),
        "RLE8": build(40, W, H, 8, 1, bytes([0, 1]), full),
    }
    out.extend(("Identify_reports_the_stored_bit_depth", kind, data) for kind, data in kinds.items())
    out.append(("An_end_of_bitmap_RLE_stream_paints_the_whole_declared_size_transparent", None,
                build(40, 300, 200, 8, 1, bytes([0, 1]), full)))
    return out


def wic_rows():
    """The files of BmpWicParityTests: (test, variant, bytes)."""
    w, h = 13, 7

    def colour(x, y):
        return (x * 0x0A0B0C + y * 0x030507) & 0xFFFFFF

    def word16(x, y):
        return (x * 2311 + y * 977) & 0xFFFF

    def indexed(header, bits, entries, colors_used=0):
        return build(header, w, h, bits, 0, rows(w, h, bits, index(bits)), palette(entries, 3 if header == 12 else 4),
                     colors_used=colors_used)

    def bitfields(header, bits, *masks):
        return build(header, w, h, bits, 3, rows(w, h, bits, word16 if bits == 16 else colour32), masks=masks)

    variants = {
        "1-bit": indexed(40, 1, 2),
        "4-bit": indexed(40, 4, 16),
        "8-bit": indexed(40, 8, 256),
        "1-bit core header": indexed(12, 1, 2),
        "4-bit core header": indexed(12, 4, 16),
        "8-bit core header": indexed(12, 8, 256),
        "8-bit short palette": indexed(40, 8, 10, colors_used=10),
        "24-bit": build(40, w, h, 24, 0, rows(w, h, 24, colour)),
        "24-bit top-down": build(40, w, -h, 24, 0, rows(w, h, 24, colour, True)),
        "24-bit core header": build(12, w, h, 24, 0, rows(w, h, 24, colour)),
        "16-bit 555": build(40, w, h, 16, 0, rows(w, h, 16, word16)),
        "16-bit 565": bitfields(40, 16, *RGB565),
        "16-bit 565 V5": bitfields(124, 16, *RGB565, 0),
        "16-bit 4444": bitfields(108, 16, 0x0F00, 0x00F0, 0x000F, 0xF000),
        "16-bit 1555": bitfields(108, 16, 0x7C00, 0x03E0, 0x001F, 0x8000),
        "32-bit": build(40, w, h, 32, 0, rows(w, h, 32, colour32)),
        "32-bit V5": build(124, w, h, 32, 0, rows(w, h, 32, colour32), masks=BGRA),
        "32-bit bitfields": bitfields(40, 32, *BGRA[:3]),
        "32-bit bitfields V3 alpha": bitfields(56, 32, *BGRA),
        "32-bit bitfields V4 alpha": bitfields(108, 32, *BGRA),
        "32-bit bitfields V5 alpha": bitfields(124, 32, *BGRA),
        "32-bit bitfields V4 no alpha mask": bitfields(108, 32, *BGRA[:3], 0),
        "32-bit bitfields 10-10-10-2": bitfields(108, 32, 0x3FF00000, 0x000FFC00, 0x000003FF, 0xC0000000),
        "32-bit bitfields alpha in the low byte": bitfields(108, 32, 0xFF000000, 0xFF0000, 0xFF00, 0xFF),
        "32-bit bitfields swapped colours": bitfields(108, 32, 0xFF, 0xFF00, 0xFF0000, 0xFF000000),
        "32-bit bitfields 4-bit alpha": bitfields(108, 32, *BGRA[:3], 0x0F000000),
        "32-bit bitfields 7-bit alpha": bitfields(108, 32, *BGRA[:3], 0x7F000000),
        "RLE8": build(40, w, h, 8, 1, bytes([3, 2, 0, 4, 9, 8, 7, 6, 0, 0, 2, 5, 0, 2, 2, 1, 4, 3, 0, 1]), palette(256, 4)),
        "RLE4": build(40, w, h, 4, 2, bytes([5, 0x12, 0, 3, 0x45, 0x60, 0, 0, 0, 2, 3, 0, 6, 0x9A, 0, 1]), palette(16, 4)),
    }
    out = [(WIC, variant, data) for variant, data in variants.items()]
    out.append((MANAGED_ONLY, "v2", bitfields(52, 32, *BGRA[:3])))
    out.append((MANAGED_ONLY, "cutPalette", indexed(40, 8, 4)))
    return out


TABLE = [{"name": f"{number:03d}", "test": test, "variant": variant, "data": data}
         for number, (test, variant, data) in enumerate(codec_rows() + wic_rows(), 1)]


class Refused(Exception):
    """The new rules refuse the file: args are the exception's name and the reason."""


KINDS = {(0, bits): "rgb" for bits in (1, 2, 4, 8, 16, 24, 32)}
KINDS.update({(1, 8): "rle", (2, 4): "rle", (3, 1): "huffman", (3, 16): "fields", (3, 32): "fields", (4, 24): "rle",
              (4, 0): "jpeg", (5, 0): "png", (6, 16): "alphafields", (6, 32): "alphafields"})


def decode(data):
    """What list B and Decision 4 give: (width, height, rows top-down of (r, g, b, a), warnings, list rows used)."""
    if len(data) < 26 or data[:2] != b"BM":
        raise Refused("MalformedFileException", "no BMP file header")
    offset, header = struct.unpack_from("<II", data, 10)
    if header == 12:
        width, height, planes, bits = struct.unpack_from("<HHHH", data, 18)
        compression = used = 0
    elif 16 <= header <= 64 or header in (108, 124):
        if len(data) < 14 + header:
            raise Refused("MalformedFileException", "the header is cut")
        width, height, planes, bits = struct.unpack_from("<iiHH", data, 18)
        compression = struct.unpack_from("<I", data, 30)[0] if header >= 20 else 0
        used = struct.unpack_from("<I", data, 46)[0] if header >= 36 else 0
    else:
        raise Refused("MalformedFileException", f"a header of {header} bytes")
    if planes != 1:
        raise Refused("MalformedFileException", f"{planes} planes")
    if width <= 0 or height == 0 or height == -2 ** 31:
        raise Refused("MalformedFileException", f"a size of {width} x {height}")
    top_down, height = height < 0, abs(height)
    if bits == 64:
        raise Refused("UnsupportedFormatException", "64 bits per pixel")
    kind = KINDS.get((compression, bits))
    if kind is None:
        raise Refused("MalformedFileException", f"compression {compression} with {bits} bits per pixel")
    if kind == "huffman":
        raise Refused("UnsupportedFormatException", "OS/2 Huffman 1D")
    if width > MAX_SIDE or height > MAX_SIDE or width * height > MAX_PIXELS:
        raise Refused("ImageLimitExceededException", f"{width} x {height} pixels")
    if kind in ("jpeg", "png"):
        raise NotImplementedError("no test builds a nested payload")
    if kind == "rle" and top_down:
        raise Refused("MalformedFileException", "RLE in a top-down file (list B (e))")
    used_rows = set()
    start = 14 + header
    if kind in ("fields", "alphafields") and header == 40:
        start += 16 if kind == "alphafields" else 12
    colours = []
    if bits <= 8:
        entry = 3 if header == 12 else 4
        count = used if 0 < used <= 1 << bits else 1 << bits
        for i in range(count):
            at = start + i * entry
            if at + entry > offset:
                break
            if at + entry > len(data):
                raise Refused("MalformedFileException", "the palette is cut by the end of the file")
            colours.append((data[at + 2], data[at + 1], data[at], 255))
    if offset < start or offset > len(data):
        raise Refused("MalformedFileException", f"a pixel offset of {offset} in a file of {len(data)} bytes (list B (g))")

    def colour(i):
        return colours[i] if i < len(colours) else (0, 0, 0, 255)

    warnings = []
    image = [[(0, 0, 0, 0)] * width for _ in range(height)]
    if kind == "rle":
        used_rows.add("B (c)")
        rle(data, offset, bits, width, height, image, colour, warnings)
        return width, height, image, warnings, used_rows
    if kind in ("fields", "alphafields"):
        count = 4 if kind == "alphafields" or header >= 56 else 3
        if 54 + count * 4 > len(data):
            raise Refused("MalformedFileException", "the masks are cut")
        masks = list(struct.unpack_from(f"<{count}I", data, 54)) + [0] * (4 - count)
    else:
        masks = {16: [0x7C00, 0x03E0, 0x001F, 0], 32: [0x00FF0000, 0x0000FF00, 0x000000FF, 0]}.get(bits)
    if masks:
        shifts = [(mask & -mask).bit_length() - 1 if mask else 0 for mask in masks]
        widths = [bin(mask).count("1") for mask in masks]
        seen = 0
        for mask, shift, size in zip(masks, shifts, widths):
            if mask != ((1 << size) - 1) << shift or mask & seen or mask >> bits:
                raise Refused("MalformedFileException", f"the mask {mask:#010x} is not one run of bits of its own")
            seen |= mask
        if masks[3]:
            used_rows.add("B (b)")
    stride = (width * bits + 31) // 32 * 4
    for k in range(height):
        row = data[offset + k * stride:offset + (k + 1) * stride]
        target = image[k if top_down else height - 1 - k]
        for x in range(width):
            if bits <= 8:
                if x * bits // 8 >= len(row):
                    break
                target[x] = colour((row[x * bits // 8] >> (8 - bits - x * bits % 8)) & ((1 << bits) - 1))
                continue
            size = bits // 8
            if (x + 1) * size > len(row):
                break
            value = int.from_bytes(row[x * size:(x + 1) * size], "little")
            if bits == 24:
                target[x] = (value >> 16, (value >> 8) & 0xFF, value & 0xFF, 255)
            else:
                r, g, b, a = (widen((value & mask) >> shift, size) if size else 0
                              for mask, shift, size in zip(masks, shifts, widths))
                target[x] = (r, g, b, a if masks[3] else 255)
        else:
            continue
        # The first pixel not wholly in the file: it and everything after it stay zero (Decision 4).
        warnings.append("bmp.truncated")
        used_rows.add("Decision 4")
        break
    return width, height, image, warnings, used_rows


def rle(data, at, bits, width, height, image, colour, warnings):
    """RLE4, RLE8 and RLE24 into image; a pixel no command paints stays transparent (list B (c))."""
    x = y = 0
    while True:
        if at + 2 > len(data):
            # The stream ends without an end-of-bitmap command: damage only if a command is cut.
            if at < len(data):
                warnings.append("bmp.truncated")
            return
        count, value = data[at], data[at + 1]
        at += 2
        if count == 0 and value == 0:
            x, y = 0, y + 1
        elif count == 0 and value == 1:
            return
        elif count == 0 and value == 2:
            if y >= height:
                warnings.append("bmp.corrupt-rle")
                return
            if at + 2 > len(data):
                warnings.append("bmp.truncated")
                return
            x, y, at = x + data[at], y + data[at + 1], at + 2
        else:
            if y >= height:
                warnings.append("bmp.corrupt-rle")
                return
            cut = False
            if count and bits == 24:
                if at + 2 > len(data):
                    warnings.append("bmp.truncated")
                    return
                values = [(data[at + 1], data[at], value, 255)] * count
                at += 2
            elif count:
                values = [colour(value if bits == 8 else value >> 4 if i % 2 == 0 else value & 15) for i in range(count)]
            else:
                size = value * 3 if bits == 24 else value if bits == 8 else (value + 1) // 2
                have = data[at:at + size]
                cut = len(have) < size
                at += size + (size & 1)
                if bits == 24:
                    values = [(have[i + 2], have[i + 1], have[i], 255) for i in range(0, len(have) - 2, 3)]
                elif bits == 8:
                    values = [colour(byte) for byte in have]
                else:
                    values = [colour(have[i // 2] >> 4 if i % 2 == 0 else have[i // 2] & 15)
                              for i in range(min(value, len(have) * 2))]
            for pixel in values:
                if x < width:
                    image[height - 1 - y][x] = pixel
                x += 1
            if cut:
                warnings.append("bmp.truncated")
                return


def pam8(width, height, image):
    header = f"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n"
    return header.encode("ascii") + bytes(sample for row in image for pixel in row for sample in pixel)


def read_pam8(path):
    """(width, height, 8-bit RGBA samples) of a PAM with MAXVAL 255 or 65535."""
    with open(path, "rb") as f:
        data = f.read()
    end = data.index(b"ENDHDR\n") + 7
    fields = dict(line.split(" ", 1) for line in data[:end].decode("ascii").splitlines()[1:-1])
    samples = data[end:]
    if fields["MAXVAL"] == "65535":
        samples = samples[::2]
    return int(fields["WIDTH"]), int(fields["HEIGHT"]), samples


def write_probe(out):
    os.makedirs(out, exist_ok=True)
    index_rows = []
    for row in TABLE:
        stem = os.path.join(out, row["name"])
        with open(stem + ".bmp", "wb") as f:
            f.write(row["data"])
        for suffix in (".new.pam", ".new.txt"):
            if os.path.exists(stem + suffix):
                os.remove(stem + suffix)
        record = {"name": row["name"], "test": row["test"], "variant": row["variant"]}
        try:
            width, height, image, warnings, used = decode(row["data"])
        except Refused as refusal:
            with open(stem + ".new.txt", "w", encoding="utf-8", newline="\n") as f:
                f.write(f"{refusal.args[0]}\n{refusal.args[1]}\n")
            record.update(outcome="refuse", exception=refusal.args[0], reason=refusal.args[1])
        else:
            with open(stem + ".new.pam", "wb") as f:
                f.write(pam8(width, height, image))
            record.update(outcome="decode", warnings=warnings, listRows=sorted(used))
        index_rows.append(record)
    with open(os.path.join(out, "index.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(index_rows, indent=2) + "\n")
    print(f"wrote {len(TABLE)} files to {out}")


def outcome(stem, kind):
    """("decode", (width, height, samples)) or ("refuse", (exception, reason)) from <stem>.<kind>.pam or .txt."""
    if os.path.exists(f"{stem}.{kind}.pam"):
        return "decode", read_pam8(f"{stem}.{kind}.pam")
    with open(f"{stem}.{kind}.txt", encoding="utf-8") as f:
        lines = f.read().splitlines()
    return "refuse", (lines[0], lines[1] if len(lines) > 1 else "")


def pixel_change(today, new):
    """The count of differing pixels and the first one, as text for both sides."""
    width, _, a = today
    b = new[2]
    differing = [i for i in range(0, len(a), 4) if a[i:i + 4] != b[i:i + 4]]
    first = differing[0]
    where = f"pixel ({first // 4 % width}, {first // 4 // width})"
    return (f"decodes; {where} is {tuple(a[first:first + 4])}",
            f"decodes; {where} is {tuple(b[first:first + 4])}; {len(differing)} of {len(a) // 4} pixels change")


def list_row(record, refused_today):
    """The list row behind a changed outcome: Decision 4 for a recovered file, list B (j) for a file today's header
    table refuses, else the row the decode used."""
    if record.get("warnings"):
        return "Decision 4"
    rows_used = record.get("listRows", [])
    return rows_used[0] if rows_used and not refused_today else "B (j)"


def write_changes(out, tool):
    with open(os.path.join(out, "index.json"), encoding="utf-8") as f:
        records = json.load(f)
    rulings = {}
    if os.path.exists(CHANGES):
        with open(CHANGES, encoding="utf-8") as f:
            rulings = {(entry["test"], entry["variant"]): entry["ruling"] for entry in json.load(f)}
    entries = []
    for row, record in zip(TABLE, records):
        stem = os.path.join(out, row["name"])
        today_kind, today = outcome(stem, "today")
        new_kind, new = outcome(stem, "new")
        warnings = record.get("warnings", [])
        suffix = "".join(f"; warning {code}" for code in warnings)
        if today_kind == "refuse" and new_kind == "refuse":
            if today[0] == new[0]:
                # Refused either way: listed only where the reason is a rule the epic changes.
                if "is not one run of bits" not in new[1] or "compression" not in today[1].lower():
                    continue
                today_text, new_text = f"{today[0]}: {today[1]}", f"{new[0]}: {new[1]} (the compression is now read)"
            else:
                today_text, new_text = today[0], f"{new[0]}: {new[1]}"
        elif today_kind == "refuse":
            today_text, new_text = f"{today[0]}: {today[1]}", f"decodes, {new[0]} x {new[1]}{suffix}"
        elif new_kind == "refuse":
            today_text, new_text = f"decodes, {today[0]} x {today[1]}", f"{new[0]}: {new[1]}"
        elif today[:2] != new[:2]:
            today_text, new_text = f"decodes, {today[0]} x {today[1]}", f"decodes, {new[0]} x {new[1]}{suffix}"
        elif today[2] != new[2]:
            today_text, new_text = pixel_change(today, new)
            new_text += suffix
        elif warnings:
            today_text, new_text = "decodes without a warning", "decodes to the same pixels" + suffix
        else:
            continue
        try:
            reference = subprocess.run([tool, stem + ".bmp", stem + ".reference.pam"], capture_output=True, text=True,
                                       timeout=60)
        except subprocess.TimeoutExpired:
            raise SystemExit(f"bmp_reference failed on {row['name']}: timed out after 60 s") from None
        if reference.returncode not in (0, 3):
            raise SystemExit(f"bmp_reference failed on {row['name']}: exit {reference.returncode}: {reference.stderr}")
        if reference.returncode == 3:
            libnsbmp = "agrees" if new_kind == "refuse" else "refuses"
        else:
            libnsbmp = "agrees" if new_kind == "decode" and read_pam8(stem + ".reference.pam") == new else "differs"
        key = (row["test"], row["variant"])
        entries.append({"test": row["test"], "variant": row["variant"], "today": today_text, "new": new_text,
                        "listRow": list_row(record, today_kind == "refuse"), "libnsbmp": libnsbmp, "ruling": rulings.get(key)})
    with open(CHANGES, "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(entries, indent=2) + "\n")
    print(f"{len(entries)} of {len(TABLE)} files change; wrote {CHANGES}")


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--out")
    mode.add_argument("--changes")
    parser.add_argument("--reference-tool")
    args = parser.parse_args(argv)
    if args.out:
        write_probe(args.out)
        return 0
    tool = args.reference_tool or os.path.join(os.environ.get("SIMPLE_TOOLS_DIR", ""), "bmp_reference")
    if not os.path.isfile(tool):
        raise SystemExit("bmp_reference not found: pass --reference-tool or set SIMPLE_TOOLS_DIR")
    write_changes(args.changes, tool)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
