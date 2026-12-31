"""Writes conformance/raw-dng, the synthetic DNG set of the commit gate: one small DNG per compression, sample format,
predictor, layout, level tag and opcode of the DNG specification 1.7.1.0, and mosaics for the demosaic methods, each
with the reference stages of LibRaw (raw_reference) and Adobe's dng_validate (raw_build.py builds both).

    python3 tools/conformance/raw_generate.py [--check] [--only TEXT] [--out DIR] | --inputs

A case's stages (cases.json `stages`; each names its file in references/, the tool that wrote it and the tolerance):
  samples   the stored samples before any mapping, the whole raw image; integers deeper than 16 bits without their low bits
  linear    after OpcodeList1, linearisation and OpcodeList2, black at 0 and white at 65535, the active area; always U16: a
            float file's 0.0-1.0 is clipped, multiplied by 65535 and rounded
  picture   three channels after demosaicing (`method`, `gains`) or as stored for LinearRaw, and OpcodeList3
  facts     LibRaw's colour facts (JSON)
A stage file starts with the line "U16|F32 width height channels" and holds little-endian samples row by row. Where both
tools read a case, the generator compares them and stops on a difference. A stage with `like` was made from that other
case, which holds the same picture in a form the tool reads correctly. The generator also stops when an opcode case has the
reference of the same file without its opcode list, or that of another one. A case may instead carry `outcome: "refuse"`.
"""

import argparse
import array
import hashlib
import json
import os
import shutil
import struct
import subprocess
import sys
import tempfile
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import generate as conformance  # noqa: E402
import raw_build  # noqa: E402

TARGET = os.path.dirname(raw_build.SOURCE)
SIZES = {1: 1, 2: 1, 3: 2, 4: 4, 5: 8, 6: 1, 7: 1, 8: 2, 9: 4, 10: 8, 11: 4, 12: 8, 13: 4, 16: 8}
CODES = {1: "B", 2: "B", 3: "H", 4: "I", 5: "II", 6: "b", 7: "B", 8: "h", 9: "i", 10: "ii", 11: "f", 12: "d", 13: "I", 16: "Q"}
CFA, LINEAR = 32803, 34892
XTRANS = [1, 1, 0, 1, 1, 2, 1, 1, 2, 1, 1, 0, 2, 0, 1, 0, 2, 1, 1, 1, 2, 1, 1, 0, 1, 1, 0, 1, 1, 2, 0, 2, 1, 2, 0, 1]
MATRIX_D65 = [6722, -635, -963, -4287, 12460, 2028, -908, 2162, 5668]
MATRIX_A = [7657, -1847, -607, -4083, 11966, 2389, -604, 1418, 7383]


class RawError(Exception):
    pass


# --- pictures ---------------------------------------------------------------------------------------------------------

def noise(x, y, channel):
    h = (x * 73856093 ^ y * 19349663 ^ channel * 83492791) & 0xFFFFFFFF
    h ^= h >> 13
    h = h * 0x5BD1E995 & 0xFFFFFFFF
    return (h ^ h >> 15) & 0xFFFF


def picture(width, height, channels=1, top=65535, low=0):
    """Ramps, blocks, stripes and noise between low and top, as integers, row by row."""
    span = top - low
    out = []
    for y in range(height):
        for x in range(width):
            for c in range(channels):
                base = (x * 5 + y * 3 + c * 17) % 211 * 150 + ((x // 13 + y // 11) % 4) * 6000
                base += 9000 if (x * 3 + y * 5) % 23 < 6 else 0
                base += noise(x, y, c) >> 6
                out.append(low + min(65535, base) * span // 65535)
    return out


# --- segment encoders -------------------------------------------------------------------------------------------------

def pack_bits(values, bits, row_samples, endian):
    """Rows padded to a byte: 8, 16 and 32 bits in the file's order, any other depth most significant bit first."""
    if bits in (8, 16, 32):
        return struct.pack(f"{endian}{len(values)}{ {8: 'B', 16: 'H', 32: 'I'}[bits]}", *values)
    out = bytearray()
    for start in range(0, len(values), row_samples):
        acc = 0
        for value in values[start:start + row_samples]:
            acc = acc << bits | value
        used = row_samples * bits
        pad = -used % 8
        out += (acc << pad).to_bytes((used + pad) // 8, "big")
    return bytes(out)


def float_bytes(values, bits, endian):
    """values as 16, 24 or 32-bit floats; 24 is 1 sign, 7 exponent (bias 63) and 16 mantissa bits, truncated."""
    if bits == 32:
        return struct.pack(f"{endian}{len(values)}f", *values)
    if bits == 16:
        return struct.pack(f"{endian}{len(values)}e", *values)
    out = bytearray()
    for value in values:
        word = struct.unpack(">I", struct.pack(">f", value))[0]
        exponent = (word >> 23 & 255) - 127 + 63
        packed = 0 if exponent <= 0 else (word >> 31) << 23 | exponent << 16 | (word >> 7 & 0xFFFF)
        out += packed.to_bytes(3, "big" if endian == ">" else "little")
    return bytes(out)


def float_predictor(row, size, stride):
    """TIFF predictor 3 over one row of big-endian floats, differencing stride bytes apart."""
    planes = b"".join(row[i::size] for i in range(size))
    return bytes((planes[i] - (planes[i - stride] if i >= stride else 0)) & 255 for i in range(len(planes)))


def horizontal(values, row_samples, stride, bits):
    out = []
    for start in range(0, len(values), row_samples):
        row = values[start:start + row_samples]
        out += [(v - (row[i - stride] if i >= stride else 0)) & (1 << bits) - 1 for i, v in enumerate(row)]
    return out


def lossless_jpeg(values, width, height, components, precision, predictor=1, restart_rows=0):
    """A one-scan SOF3 stream of width x height MCUs of components samples; 17 categories in 5-bit codes."""
    out = bytearray(b"\xff\xd8\xff\xc4" + struct.pack(">HB", 2 + 1 + 16 + 17, 0) + bytes([0, 0, 0, 0, 17] + [0] * 11)
                    + bytes(range(17)))
    out += b"\xff\xc3" + struct.pack(">HBHHB", 8 + 3 * components, precision, height, width, components)
    for i in range(components):
        out += bytes([i + 1, 0x11, 0])
    if restart_rows:
        out += b"\xff\xdd" + struct.pack(">HH", 4, restart_rows * width)
    out += b"\xff\xda" + struct.pack(">HB", 6 + 2 * components, components)
    for i in range(components):
        out += bytes([i + 1, 0])
    out += bytes([predictor, 0, 0])
    acc = used = 0

    def flush(final):
        nonlocal acc, used
        if final and used % 8:
            pad = -used % 8
            acc, used = acc << pad | (1 << pad) - 1, used + pad
        while used >= 8:
            used -= 8
            byte = acc >> used & 255
            out.append(byte)
            if byte == 255:
                out.append(0)
        acc &= (1 << used) - 1

    row = width * components
    marker = 0
    for y in range(height):
        first = y == 0 or restart_rows and y % restart_rows == 0
        if first and y:
            flush(True)
            out += bytes([255, 0xD0 + marker])
            marker = (marker + 1) % 8
        line = values[y * row:(y + 1) * row]
        above = values[(y - 1) * row:y * row] if not first else None
        for i, value in enumerate(line):
            ra = line[i - components] if i >= components else None
            if first:
                guess = 1 << precision - 1 if ra is None else ra
            elif ra is None:
                guess = above[i]
            else:
                rb, rc = above[i], above[i - components]
                guess = (ra, rb, rc, ra + rb - rc, ra + (rb - rc >> 1), rb + (ra - rc >> 1), ra + rb >> 1)[predictor - 1]
            diff = (value - guess) & 0xFFFF
            diff = diff - 65536 if diff > 32768 else diff
            size = abs(diff).bit_length() if diff != 32768 else 16
            acc, used = acc << 5 | size, used + 5
            if 0 < size < 16:
                acc, used = acc << size | (diff if diff > 0 else diff + (1 << size) - 1), used + size
            flush(False)
    flush(True)
    return bytes(out + b"\xff\xd9")


def jpeg_xl(values, width, height, channels, real=False, distance=0, top=65535):
    """A bare JPEG XL codestream of a linear picture by the pinned cjxl (metadata_tools.json's libjxl)."""
    space = "RGB_D65_SRG_Rel_Lin" if channels == 3 else "Gra_D65_Rel_Lin"
    with tempfile.TemporaryDirectory() as work:
        out = os.path.join(work, "out.jxl")
        if real:
            source = os.path.join(work, "in.pfm")
            lines = [values[y * width * channels:(y + 1) * width * channels] for y in range(height)]
            body = b"".join(struct.pack(f"<{len(line)}f", *line) for line in reversed(lines))
            head = f"{'PF' if channels == 3 else 'Pf'}\n{width} {height}\n-1.0\n"
        else:
            source = os.path.join(work, "in.ppm")
            body = struct.pack(f">{len(values)}H", *values)
            head = f"P{6 if channels == 3 else 5}\n{width} {height}\n{top}\n"
        with open(source, "wb") as f:
            f.write(head.encode() + body)
        command = [*conformance.metadata_tools("libjxl")["cjxl"], source, out, "--quiet", "--container=0", "-d",
                   str(distance), "-e", "5", "--num_threads=0", "-x", f"color_space={space}"]
        result = subprocess.run(command, capture_output=True, text=True, timeout=120)
        if result.returncode != 0:
            raise RawError(f"cjxl: {result.stderr[-400:]}")
        with open(out, "rb") as f:
            return f.read()


# --- the DNG writer ---------------------------------------------------------------------------------------------------

def write_tiff(ifds, endian="<", big=False):
    """ifds: a list of [entries, segments, subIfds]; entries maps a tag to (type, values), segments go to tag 273/324.
    Returns the file: header, then each IFD's data before its table."""
    head = (b"II" if endian == "<" else b"MM") + (struct.pack(endian + "HHHQ", 43, 8, 0, 0) if big
                                                  else struct.pack(endian + "HI", 42, 0))
    out = bytearray(head)
    word, count_code, inline = ("Q", "Q", 8) if big else ("I", "H", 4)

    def table(ifd):
        entries, segments, subs = dict(ifd[0]), ifd[1], ifd[2]
        sub_offsets = [table(sub) for sub in subs]
        if sub_offsets:
            entries[330] = (16 if big else 4, sub_offsets)
        if segments:
            offsets = []
            for segment in segments:
                out.extend(b"\0" * (len(out) % 2))
                offsets.append(len(out))
                out.extend(segment)
            tiled = 322 in entries
            entries[324 if tiled else 273] = (16 if big else 4, offsets)
            entries[325 if tiled else 279] = (4, [len(segment) for segment in segments])
        rows = []
        for tag, (kind, values) in sorted(entries.items()):
            raw = bytes(values) if isinstance(values, (bytes, bytearray)) else b"".join(
                struct.pack(endian + CODES[kind], *(value if isinstance(value, tuple) else (value,))) for value in values)
            count = len(raw) // SIZES[kind]
            if len(raw) > inline:
                out.extend(b"\0" * (len(out) % 2))
                at, raw = len(out), out.extend(raw)
                raw = struct.pack(endian + word, at)
            rows.append(struct.pack(endian + "HH" + word, tag, kind, count) + raw.ljust(inline, b"\0"))
        out.extend(b"\0" * (len(out) % 2))
        at = len(out)
        out.extend(struct.pack(endian + count_code, len(rows)) + b"".join(rows) + struct.pack(endian + word, 0))
        return at

    first = table(ifds)
    struct.pack_into(endian + word, out, 8 if big else 4, first)
    return bytes(out)


def rational(value, scale=10000):
    return (round(value * scale), scale)


def read_tags(data):
    """The first directory of a classic TIFF: its byte order, and {tag: values} of its integer and float entries."""
    e = "<" if data[:2] == b"II" else ">"
    at, tags = struct.unpack_from(e + "I", data, 4)[0], {}
    for i in range(struct.unpack_from(e + "H", data, at)[0]):
        tag, kind, count, value = struct.unpack_from(e + "HHII", data, at + 2 + i * 12)
        where = at + 10 + i * 12 if SIZES[kind] * count <= 4 else value
        if len(CODES[kind]) == 1:
            tags[tag] = struct.unpack_from(f"{e}{count}{CODES[kind]}", data, where)
    return e, tags


def tiff_strip(name):
    """The first strip of a case of the TIFF corpus: a complete stream when the file has no JPEGTables."""
    with open(os.path.join(os.path.dirname(TARGET), "tiff", "cases", name), "rb") as f:
        data = f.read()
    tags = read_tags(data)[1]
    return data[tags[273][0]:tags[273][0] + tags[279][0]]


def dng(width, height, segments, photometric=CFA, bits=16, samples=1, compression=1, raw=None, common=None, tile=None,
        rows=None, sample_format=1, predictor=1, endian="<", big=False, preview=False, cfa=(0, 1, 1, 2), matrix2=True):
    """One DNG around already encoded segments; raw and common add or replace tags of the raw and the first IFD."""
    entries = {254: (4, [0]), 256: (4, [width]), 257: (4, [height]), 258: (3, [bits] * samples), 259: (3, [compression]),
               262: (3, [photometric]), 277: (3, [samples]), 284: (3, [1])}
    if tile:
        entries.update({322: (4, [tile[0]]), 323: (4, [tile[1]])})
    else:
        entries[278] = (4, [rows or height])
    if photometric == CFA:
        side = 6 if len(cfa) == 36 else 2
        entries.update({33421: (3, [side, side]), 33422: (1, list(cfa)), 50710: (1, [0, 1, 2]), 50711: (3, [1])})
    if sample_format != 1:
        entries[339] = (3, [sample_format] * samples)
    if predictor != 1:
        entries[317] = (3, [predictor])
    entries.update(raw or {})
    first = {271: (2, b"Darkraise\0"), 272: (2, b"Synthetic\0"), 274: (3, [1]), 50706: (1, [1, 7, 1, 0]),
             50707: (1, [1, 4, 0, 0]), 50708: (2, b"Darkraise Synthetic\0"),
             50778: (3, [21]), 50721: (10, [(v, 10000) for v in MATRIX_D65]), 50728: (5, [(1, 2), (1, 1), (5, 8)])}
    if matrix2:
        first.update({50778: (3, [17]), 50779: (3, [21]), 50721: (10, [(v, 10000) for v in MATRIX_A]),
                      50722: (10, [(v, 10000) for v in MATRIX_D65])})
    first.update(common or {})
    first = {tag: value for tag, value in first.items() if value is not None}
    if not preview:
        return write_tiff([{**first, **entries}, segments, []], endian, big)
    small = {254: (4, [1]), 256: (4, [16]), 257: (4, [12]), 258: (3, [8, 8, 8]), 259: (3, [1]), 262: (3, [2]),
             277: (3, [3]), 278: (4, [12]), 284: (3, [1])}
    return write_tiff([{**first, **small}, [bytes(picture(16, 12, 3, 255))], [[entries, segments, []]]], endian, big)


def tiles(values, width, height, tile, channels=1, fill=0):
    """The sample lists of the tiles covering a picture, padded with fill."""
    out = []
    for top in range(0, height, tile[1]):
        for left in range(0, width, tile[0]):
            cell = []
            for y in range(top, top + tile[1]):
                for x in range(left, left + tile[0]):
                    at = (y * width + x) * channels
                    cell += values[at:at + channels] if x < width and y < height else [fill] * channels
            out.append(cell)
    return out


def interleaved(values, width, rows, columns=1):
    """RowInterleaveFactor and ColumnInterleaveFactor: a whole picture regrouped as rows x columns fields, before it is cut
    into tiles."""
    height = len(values) // width
    across = [x for field in range(columns) for x in range(field, width, columns)]
    return [values[y * width + x] for field in range(rows) for y in range(field, height, rows) for x in across]


# --- opcodes ----------------------------------------------------------------------------------------------------------

def opcodes(*items):
    """items: (id, flags, parameter bytes)."""
    return (7, struct.pack(">I", len(items)) + b"".join(
        struct.pack(">IIII", code, 0x01060000 if code == 14 else 0x01030000, flags, len(data)) + data for code, flags, data in items))


def area(top, left, bottom, right, plane=0, planes=1, row_pitch=1, col_pitch=1):
    return struct.pack(">8I", top, left, bottom, right, plane, planes, row_pitch, col_pitch)


def gain_map(rect, rows, cols, values, planes=1):
    return rect + struct.pack(">IIddddI", rows, cols, 1 / (rows - 1), 1 / (cols - 1), 0, 0, planes) + struct.pack(
        f">{len(values)}f", *values)


# --- cases ------------------------------------------------------------------------------------------------------------

W, H = 96, 80
# A one-channel LinearRaw picture carries no colour tag.
GREY = {tag: None for tag in (50721, 50722, 50728, 50778, 50779)}
# Baseline streams of the JPEG corpus used as the one segment of a lossy DNG: name, file, size, components, tolerance.
# The SDK carries a libjpeg whose colour rounding and 4:2:0 upsampling are not libjpeg-turbo's.
LOSSY = [("rgb-444", "synthetic-huff-base-444-q90.jpg", (32, 32), 3, 1),
         ("rgb-420", "photo-huff-base-420-q90.jpg", (48, 40), 3, 8),
         ("gray", "grayphoto-huff-base-gray-q90.jpg", (48, 40), 1, 0)]
TWELVE_BITS = "jpeg-gray-12.tif"


def cases():
    """(id, DNG bytes, stages) of every case; a stage is (name, tool, options)."""
    both, libraw, adobe = ("samples", "both", {}), ("samples", "libraw", {}), ("samples", "dng_validate", {})
    linear = ("linear", "dng_validate", {"tolerance": 1})
    facts = ("facts", "libraw", {"tolerance": 1e-5})

    seven = {50706: (1, [1, 7, 1, 0]), 50707: (1, [1, 7, 1, 0])}
    for bits, endian in ((8, "<"), (10, "<"), (12, ">"), (14, "<"), (16, "<"), (16, ">")):
        values = picture(W, H, top=(1 << bits) - 1)
        extra = {50712: (3, [i * 257 for i in range(256)])} if bits == 8 else {}
        yield (f"none-{bits}-{'le' if endian == '<' else 'be'}",
               dng(W, H, [pack_bits(values, bits, W, endian)], bits=bits, endian=endian, raw=extra),
               [adobe if extra else both])
    values = picture(W, H, 3)
    yield "none-linear-rgb16", dng(W, H, [pack_bits(values, 16, W * 3, "<")], LINEAR, 16, 3), [both]
    yield "none-linear-gray16", dng(W, H, [pack_bits(picture(W, H), 16, W, "<")], LINEAR, common=GREY), [adobe]
    rows = [pack_bits(picture(W, H, top=4095)[i * W:(i + 24) * W], 12, W, "<") for i in range(0, H, 24)]
    yield "none-12-strips", dng(W, H, rows, bits=12, rows=24), [both]
    cells = tiles(picture(90, 70, top=16383), 90, 70, (32, 48))
    yield "none-14-tiles", dng(90, 70, [pack_bits(c, 14, 32, "<") for c in cells], bits=14, tile=(32, 48)), [both]

    mosaic = picture(W, H, top=16383)
    for predictor in range(1, 8):
        yield (f"ljpeg-2c-p{predictor}", dng(W, H, [lossless_jpeg(mosaic, W // 2, H, 2, 14, predictor)], bits=14,
                                              compression=7), [both])
    yield "ljpeg-1c", dng(W, H, [lossless_jpeg(mosaic, W, H, 1, 14)], bits=14, compression=7), [both]
    yield "ljpeg-half-height", dng(W, H, [lossless_jpeg(mosaic, W, H // 2, 2, 14)], bits=14, compression=7), [both]
    wide = [0 if (x + y) % 2 else 65535 if x % 3 else 32768 for y in range(H) for x in range(W)]
    yield "ljpeg-16-full-range", dng(W, H, [lossless_jpeg(wide, W // 2, H, 2, 16)], compression=7), [both]
    # LibRaw applies the selected predictor to the first row after a restart marker, where T.81 H.1.2.1 has predictor 1.
    for predictor in (1, 4, 6, 7):
        yield (f"ljpeg-restart-p{predictor}", dng(W, H, [lossless_jpeg(mosaic, W // 2, H, 2, 14, predictor, 8)], bits=14,
                                                   compression=7), [adobe])
    cells = tiles(picture(90, 70, top=16383), 90, 70, (32, 48), fill=8191)
    yield ("ljpeg-tiles-be", dng(90, 70, [lossless_jpeg(c, 16, 48, 2, 14) for c in cells], bits=14, compression=7,
                                  tile=(32, 48), endian=">"), [both])
    yield ("ljpeg-row-interleave", dng(W, H, [lossless_jpeg(interleaved(mosaic, W, 2), W // 2, H, 2, 14)], bits=14,
                                       compression=7, raw={50975: (4, [2])}), [adobe])
    cells = tiles(interleaved(picture(90, 70), 90, 3, 2), 90, 70, (32, 48))
    yield ("none-interleave-tiles", dng(90, 70, [pack_bits(c, 16, 32, "<") for c in cells], tile=(32, 48),
                                        raw={50975: (4, [3]), 52547: (4, [2])}, common=seven), [adobe])
    yield ("ljpeg-linear-rgb", dng(W, H, [lossless_jpeg(values, W, H, 3, 16)], LINEAR, 16, 3, 7), [both])

    for bits in (20, 24, 32):
        deep = [v << bits - 16 | noise(i, 7, 3) >> 32 - bits for i, v in enumerate(picture(W, H))]
        scale = {50714: (4, [1024 << bits - 16]), 50717: (4, [60000 << bits - 16])}
        stages = [("samples", "dng_validate", {"shift": bits - 16}), linear]
        yield f"none-{bits}", dng(W, H, [pack_bits(deep, bits, W, "<")], bits=bits, raw=scale), stages
    data = zlib.compress(pack_bits(horizontal(deep, W, 1, 32), 32, W, "<"), 6)
    yield "deflate-32-p2", dng(W, H, [data], bits=32, compression=8, predictor=2, raw=scale), stages

    for predictor, stride in ((1, 0), (2, 1), (34892, 2), (34893, 4)):
        data = horizontal(picture(W, H), W, stride, 16) if stride else picture(W, H)
        yield (f"deflate-16-p{predictor}", dng(W, H, [zlib.compress(pack_bits(data, 16, W, "<"), 6)], compression=8,
                                                predictor=predictor), [adobe])
    unit = [v / 65535 for v in picture(W, H)]
    for bits in (16, 24, 32):
        plain = float_bytes(unit, bits, "<")
        yield (f"none-float{bits}", dng(W, H, [plain], bits=bits, sample_format=3, raw={50717: (4, [1])}), [adobe])
        size = bits // 8
        big = float_bytes(unit, bits, ">")
        for predictor, stride in ((3, 1), (34894, 2), (34895, 4)):
            data = b"".join(float_predictor(big[i:i + W * size], size, stride) for i in range(0, len(big), W * size))
            yield (f"deflate-float{bits}-p{predictor}",
                   dng(W, H, [zlib.compress(data, 6)], bits=bits, sample_format=3, compression=8, predictor=predictor,
                       raw={50717: (4, [1])}, endian="<"), [adobe if stride != 2 or bits == 24 else both])

    jpeg = os.path.join(os.path.dirname(TARGET), "jpeg", "cases")
    for name, file, size, channels, tolerance in LOSSY:
        with open(os.path.join(jpeg, file), "rb") as f:
            stream = f.read()
        yield (f"lossy-jpeg-{name}", dng(*size, [stream], LINEAR, 8, channels, 34892, common=GREY if channels == 1 else None),
               [("samples", "dng_validate", {"tolerance": tolerance})])
    # Blackmagic cameras store 12-bit DCT frames under compression 7, two rows of the tile side by side in one row of the
    # frame, with 16-bit quantisation tables; LibRaw reads nothing else. The TIFF corpus's stream of 5 x 2 blocks becomes one
    # of 10 x 1, four times.
    twelve = tiff_strip(TWELVE_BITS)
    table = twelve.index(b"\xff\xdb\0\x43\0")
    twelve = (twelve[:table] + b"\xff\xdb\0\x83\x10" + b"".join(bytes([0, v]) for v in twelve[table + 5:table + 69])
              + twelve[table + 69:]).replace(struct.pack(">BHH", 12, 16, 40), struct.pack(">BHH", 12, 8, 80), 1)
    yield ("jpeg-dct-12", dng(80, 32, [twelve] * 4, bits=12, compression=7, tile=(40, 16)),
           [("samples", "libraw", {"tolerance": 1})])
    quads = interleaved(picture(W, H), W, 2, 2)
    yield ("jxl-mosaic-interleaved", dng(W, H, [jpeg_xl(quads, W, H, 1)], compression=52546, common=seven,
                                          raw={50975: (4, [2]), 52547: (4, [2])}), [adobe])
    yield "jxl-mosaic", dng(W, H, [jpeg_xl(picture(W, H), W, H, 1)], compression=52546, common=seven), [adobe]
    # dng_validate widens these samples to 16 bits and still applies the 12-bit white level, so nearly all of them clip.
    values = picture(W, H, top=4095)
    like = {"like": ("none-12-be", dng(W, H, [pack_bits(values, 12, W, ">")], bits=12, endian=">"))}
    yield ("jxl-mosaic-12", dng(W, H, [jpeg_xl(values, W, H, 1, top=4095)], bits=12, compression=52546, common=seven),
           [("samples", "dng_validate", like), ("linear", "dng_validate", {"tolerance": 1, **like})])
    values = picture(W, H, 3)
    yield ("jxl-linear-rgb16", dng(W, H, [jpeg_xl(values, W, H, 3)], LINEAR, 16, 3, 52546, common=seven), [adobe])
    yield ("jxl-linear-lossy", dng(W, H, [jpeg_xl(values, W, H, 3, distance=1)], LINEAR, 16, 3, 52546, common=seven),
           [("samples", "dng_validate", {"tolerance": 1})])
    yield ("jxl-linear-float", dng(W, H, [jpeg_xl([v / 65535 for v in values], W, H, 3, real=True)], LINEAR, 16, 3, 52546,
                                   common=seven, sample_format=3),
           [("samples", "dng_validate", {"tolerance": 1e-4})])

    plain16 = pack_bits(picture(W, H, top=16383, low=900), 16, W, "<")
    levels = {
        "black-scalar": {50714: (4, [1024]), 50717: (4, [15000])},
        "black-pattern": {50713: (3, [2, 2]), 50714: (5, [(1000, 1), (4101, 4), (1050, 1), (980, 1)]), 50717: (4, [16000])},
        "black-delta-h": {50714: (4, [1024]), 50715: (10, [rational((i % 7) - 3.25) for i in range(W)]), 50717: (4, [15000])},
        "black-delta-v": {50714: (4, [1024]), 50716: (10, [rational((i % 5) - 1.5) for i in range(H)]), 50717: (4, [15000])},
        "linearization": {50712: (3, [min(65535, i * i >> 12) for i in range(16000)]), 50714: (4, [300]), 50717: (4, [60000])},
        "active-area": {50829: (4, [5, 3, 77, 91]), 50714: (4, [1024]), 50717: (4, [15000]),
                        50719: (5, [(2, 1), (4, 1)]), 50720: (5, [(80, 1), (60, 1)])},
    }
    real = {50714: (5, [(401, 2)]), 50717: (4, [3800])}
    yield ("levels-float32", dng(W, H, [float_bytes([v * 4000 for v in unit], 32, "<")], bits=32, sample_format=3, raw=real),
           [linear])
    for name, tags in levels.items():
        yield f"levels-{name}", dng(W, H, [plain16], raw=tags), [linear, facts]

    full = area(0, 0, H, W)
    odd = area(1, 0, H, W, row_pitch=2, col_pitch=2)
    lists = {
        "bad-constant": (51008, opcodes((4, 0, struct.pack(">II", 0, 0)))),
        "bad-list": (51008, opcodes((5, 0, struct.pack(">III", 0, 3, 1) + struct.pack(">6I", 10, 10, 31, 40, 32, 41)
                                      + struct.pack(">4I", 50, 20, 52, 24)))),
        "map-table": (51009, opcodes((7, 0, odd + struct.pack(">I", 4096) + struct.pack(">4096H", *[min(65535, i * 16 + 500) for i in range(4096)])))),
        "map-polynomial": (51009, opcodes((8, 0, full + struct.pack(">I", 3) + struct.pack(">4d", 0.01, 0.6, 0.1, 0.25)))),
        "gain-map": (51009, opcodes((9, 0, gain_map(odd, 3, 4, [1, 1.1, 1.2, 1.3, 1, 1.5, 1.4, 1.2, 0.9, 1, 1.1, 1.25])))),
        "scale-row": (51009, opcodes((12, 0, full + struct.pack(">I", H) + struct.pack(f">{H}f", *[1 + (i % 9 - 4) / 50 for i in range(H)])))),
        "scale-column": (51009, opcodes((13, 0, full + struct.pack(">I", W) + struct.pack(f">{W}f", *[1 + (i % 9 - 4) / 50 for i in range(W)])))),
        "optional-unknown": (51009, opcodes((99, 1, b"\1\2\3\4"), (12, 0, full + struct.pack(">I", H) + struct.pack(f">{H}f", *[0.5] * H)))),
    }
    holed = picture(W, H, top=60000, low=100)
    for at in (10 * W + 10, 31 * W + 40, 32 * W + 41, 45 * W + 45, 60 * W + 71):
        holed[at] = 0
    stored = [pack_bits(holed, 16, W, "<")]
    changed = ("linear", "dng_validate", {"tolerance": 1, "bare": dng(W, H, stored)})
    # dng_validate reads memory past a table that is shorter than the range of the samples; the specification repeats the
    # last entry, so the reference is that of the table written out in full.
    filled = [min(65535, i * 16 + 500) for i in range(65536)]
    likes = {"map-table": ("opcode-map-table with 65536 entries",
                           dng(W, H, stored, raw={51009: opcodes((7, 0, odd + struct.pack(">I", 65536) + struct.pack(">65536H", *filled)))}))}
    # dng_validate takes the phases 0 and 3 for green, the specification for red and blue. The pattern of these files has red
    # first, so the reference of their phase 0 is the tool's result for phase 1.
    likes |= {name: ("opcode-" + name + " with phase 1", dng(W, H, stored, raw={51008: value})) for name, value in {
        "bad-constant": opcodes((4, 0, struct.pack(">II", 0, 1))),
        "bad-list": opcodes((5, 0, struct.pack(">III", 1, 3, 1) + struct.pack(">6I", 10, 10, 31, 40, 32, 41)
                             + struct.pack(">4I", 50, 20, 52, 24)))}.items()}
    for name, (tag, value) in lists.items():
        like = {"like": likes[name]} if name in likes else {}
        yield f"opcode-{name}", dng(W, H, stored, raw={tag: value}), [("linear", "dng_validate", {"tolerance": 1, "bare": dng(W, H, stored), **like})]
    # The active area counts from the trimmed picture's corner, and dng_validate fills it up where it is larger.
    trim = opcodes((6, 0, struct.pack(">4I", 4, 6, 70, 90)))
    yield "opcode-trim", dng(W, H, stored, raw={51008: trim, 50829: (4, [0, 0, 66, 84])}), [changed]
    yield "opcode-trim-linear", dng(W, H, stored, raw={51009: opcodes((6, 0, struct.pack(">4I", 8, 2, 60, 80)))}), [changed]
    # The deltas are fractions of the logical range 0.0-1.0; dng_validate adds them to 16-bit pictures in sample units, so
    # only its float path is a reference.
    stored = [float_bytes([v / 65535 for v in holed], 32, "<")]
    changed = ("linear", "dng_validate", {"tolerance": 1, "bare": dng(W, H, stored, bits=32, sample_format=3)})
    for name, code, count in (("row", 10, H // 2), ("column", 11, W // 2)):
        deltas = struct.pack(f">I{count}f", count, *[(i % 9 - 4) / 100 for i in range(count)])
        yield (f"opcode-delta-{name}", dng(W, H, stored, bits=32, sample_format=3, raw={51009: opcodes((code, 0, odd + deltas))}),
               [changed])
    ramp = struct.pack(f">I{H}f", H, *[0.5 + i / H for i in range(H)])
    stored = [float_bytes([v * 4000 for v in unit], 32, "<")]
    changed = ("linear", "dng_validate", {"tolerance": 1, "bare": dng(W, H, stored, bits=32, sample_format=3, raw=real)})
    yield ("opcode-float32-levels", dng(W, H, stored, bits=32, sample_format=3, raw={**real, 51009: opcodes((12, 0, full + ramp))}),
           [changed])

    rgb = pack_bits(picture(W, H, 3, 60000, 100), 16, W * 3, "<")
    warp = struct.pack(">I", 1) + struct.pack(">8d", 1, 0.02, -0.01, 0.005, 0.001, -0.002, 0.5, 0.5)
    lateral = struct.pack(">I", 3) + struct.pack(">20d", 0.999, 0.01, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1.001, -0.01, 0, 0, 0, 0, 0.5, 0.5)
    # The number beside each is its tolerance, as measured. A warp is not at 0, because in 28 to 54 of its 23,040 samples a sum
    # near a half rounds to the other side.
    third = {
        "warp-rectilinear": (1, warp, 1),
        "warp-lateral": (1, lateral, 1),
        "warp-fisheye": (2, struct.pack(">I", 1) + struct.pack(">6d", 1, -0.02, 0.01, 0, 0.5, 0.5), 1),
        "vignette": (3, struct.pack(">7d", 0.3, 0.1, 0.05, 0, 0, 0.5, 0.5), 2),
        "gain-map-rgb": (9, gain_map(area(0, 0, H, W, 0, 3), 2, 2, [1, 1.1, 1, 1.2, 1, 1, 1.1, 1, 1, 0.9, 1, 1.3], 3), 2),
        # More planes in the map than in its area, which starts at the second channel.
        "gain-map-planes": (
            9, gain_map(area(0, 0, H, W, 1, 2), 2, 2, [1.3, 1.1, 0.7, 1.4, 0.9, 0.8, 1.2, 1, 0.6, 1.3, 1.2, 0.9], 3), 2),
    }
    bare = dng(W, H, [rgb], LINEAR, 16, 3)
    for name, (code, data, tolerance) in third.items():
        yield (f"opcode3-{name}", dng(W, H, [rgb], LINEAR, 16, 3, raw={51022: opcodes((code, 0, data))}),
               [("picture", "dng_validate", {"tolerance": tolerance, "bare": bare})])

    for name, pattern in (("rggb", (0, 1, 1, 2)), ("grbg", (1, 0, 2, 1)), ("gbrg", (1, 2, 0, 1)), ("bggr", (2, 1, 1, 0))):
        data = dng(W, H, [pack_bits(picture(W, H), 16, W, "<")], cfa=pattern)
        yield (f"demosaic-{name}", data, [("picture", "libraw", {"method": "ahd", "gains": "unity"})]
               + ([("picture", "libraw", {"method": "ppg", "gains": "unity"}),
                   ("picture", "libraw", {"method": "ahd", "gains": "shot"})] if name == "rggb" else []))
    # LibRaw's X-Trans interpolation refuses a picture smaller than its 512-pixel tile; both cross a tile seam.
    big = pack_bits(picture(528, 520), 16, 528, "<")
    yield "demosaic-bayer-seam", dng(528, 520, [big]), [("picture", "libraw", {"method": "ahd", "gains": "shot"})]
    yield ("demosaic-xtrans", dng(528, 520, [big], cfa=XTRANS),
           [("picture", "libraw", {"method": "xtrans1", "gains": "unity"}),
            ("picture", "libraw", {"method": "xtrans3", "gains": "unity"})])

    plain = pack_bits(picture(W, H), 16, W, "<")
    yield "colour-one-matrix", dng(W, H, [plain], matrix2=False), [facts]
    yield "colour-balance", dng(W, H, [plain], common={
        50723: (10, [rational(v) for v in (1.1, 0, 0, 0, 1, 0, 0, 0, 0.9)]),
        50724: (10, [rational(v) for v in (1.05, 0, 0, 0, 1, 0, 0, 0, 0.95)]),
        50727: (5, [rational(v) for v in (1.2, 1, 0.8)])}), [facts]
    yield "colour-white-xy", dng(W, H, [plain], common={50728: None, 50729: (5, [(3127, 10000), (3290, 10000)])}), [facts]

    yield "layout-preview-subifd", dng(W, H, [plain], preview=True, common={274: (3, [6])}), [both, facts]
    yield "layout-bigtiff", dng(W, H, [plain], big=True), [adobe]
    yield "layout-bigtiff-be", dng(W, H, [pack_bits(picture(W, H), 16, W, ">")], big=True, endian=">", preview=True), [adobe]

    refuse = [("refuse", "none", {})]
    good = dng(W, H, [plain])
    yield "refuse-cut", good[:len(good) // 3], refuse
    yield "refuse-white-below-black", dng(W, H, [plain], raw={50714: (4, [2000]), 50717: (4, [1000])}), refuse
    yield "refuse-compression", dng(W, H, [plain], compression=5), refuse
    yield "refuse-mandatory-opcode", dng(W, H, [plain], raw={51009: opcodes((99, 0, b"\0" * 4))}), refuse
    yield "refuse-huge", dng(60000, 60000, [plain]), refuse
    yield "refuse-staggered-layout", dng(W, H, [plain], raw={50711: (3, [2])}), refuse
    four = [(v, 10000) for v in (*MATRIX_D65, 100, 9000, 900)]
    yield ("refuse-cfa-four-colours", dng(W, H, [plain], cfa=(0, 1, 3, 2), matrix2=False, raw={50710: (1, [0, 1, 2, 3])},
                                           common={50721: (10, four), 50728: (5, [(1, 2), (1, 1), (5, 8), (3, 4)])}), refuse)
    yield ("refuse-linear-four", dng(W, H, [pack_bits(picture(W, H, 4), 16, W * 4, "<")], LINEAR, 16, 4, matrix2=False,
                                      common={50721: (10, four), 50728: (5, [(1, 2), (1, 1), (5, 8), (3, 4)])}), refuse)
    yield ("refuse-planar", dng(W, H, [pack_bits(picture(W, H, 3), 16, W, "<")], LINEAR, 16, 3, raw={284: (3, [2])}), refuse)


# --- references -------------------------------------------------------------------------------------------------------

BLOCK = 1 << 20


class References:
    def __init__(self, tools, work):
        self.tools, self.work = tools, work

    def run(self, tool, *arguments):
        result = subprocess.run([os.path.join(self.tools, tool), *arguments], capture_output=True, text=True, timeout=120)
        if result.returncode != 0:
            raise RawError(f"{tool} {' '.join(arguments)}: exit {result.returncode}: {(result.stdout + result.stderr)[-600:]}")
        return result.stdout

    def libraw(self, path, stage, options):
        out = os.path.join(self.work, "libraw.out")
        if stage == "facts":
            facts = json.loads(self.run("raw_reference", "facts", path))
            return (json.dumps(facts, indent=1) + "\n").encode()
        if stage == "samples":
            self.run("raw_reference", "samples", path, out)
        else:
            self.run("raw_reference", "demosaic", path, options["method"], options["gains"], out)
        with open(out, "rb") as f:
            return f.read()

    def dng_validate(self, path, stage, options):
        out = os.path.join(self.work, "stage.tif")
        if os.path.exists(out):
            os.remove(out)
        self.run("dng_validate", {"samples": "-1", "linear": "-2", "picture": "-3"}[stage], out, path)
        return read_tiff(out, options.get("shift", 0), stage != "samples")


def read_tiff(path, shift=0, linear=False):
    """A dng_validate stage image (uncompressed, chunky) as a stage file; half and 24-bit floats become F32, or U16 for a
    linear stage, and integers over 16 bits lose their low `shift` bits."""
    with open(path, "rb") as f:
        data = f.read()
    e, tags = read_tags(data)
    width, height, bits = tags[256][0], tags[257][0], tags[258][0]
    channels, real = tags.get(277, (1,))[0], tags.get(339, (1,))[0] == 3
    if tags.get(259, (1,))[0] != 1 or tags.get(284, (1,))[0] != 1 or 273 not in tags:
        raise RawError(f"{path}: not the plain strips dng_validate writes")
    pixels = b"".join(data[o:o + n] for o, n in zip(tags[273], tags[279]))
    del data
    code = {(8, False): "B", (16, False): "H", (32, False): "I", (16, True): "e", (32, True): "f"}[bits, real]
    if bits == 32 and not real and not shift:
        raise RawError(f"{path}: 32-bit integers, and no shift for them")
    kind = "F32" if real and not linear else "U16"
    header = f"{kind} {width} {height} {channels}\n".encode()
    if e == "<" and code == {"U16": "H", "F32": "f"}[kind]:
        return header + pixels[:width * height * channels * bits // 8]
    out = bytearray(header)
    samples = width * height * channels
    # In blocks: as Python's numbers, a whole picture of a camera would take several gigabytes.
    for at in range(0, samples, BLOCK):
        values = struct.unpack_from(f"{e}{min(BLOCK, samples - at)}{code}", pixels, at * bits // 8)
        if shift:
            values = [value >> shift for value in values]
        elif real and linear:
            values = [int(min(max(value, 0.0), 1.0) * 65535 + 0.5) for value in values]
        out += struct.pack(f"<{len(values)}{'f' if kind == 'F32' else 'H'}", *values)
    return bytes(out)


def generate(out, only):
    tools = os.path.join(raw_build.build(raw_build.load_pins()), "bin")
    shutil.rmtree(os.path.join(out, "cases"), ignore_errors=True)
    shutil.rmtree(os.path.join(out, "references"), ignore_errors=True)
    os.makedirs(os.path.join(out, "cases"))
    os.makedirs(os.path.join(out, "references"))
    listing, failures, opcode_hashes = [], [], {}
    with tempfile.TemporaryDirectory() as work:
        references = References(tools, work)
        for name, data, stages in cases():
            if only and only not in name:
                continue
            path = os.path.join(out, "cases", name + ".dng")
            with open(path, "wb") as f:
                f.write(data)
            entry = {"id": name, "file": f"cases/{name}.dng", "sha256": hashlib.sha256(data).hexdigest(), "stages": []}
            listing.append(entry)
            if stages[0][0] == "refuse":
                entry.update(outcome="refuse")
                continue
            for stage, tool, options in stages:
                read, bare, like = path, os.path.join(work, "bare.dng"), options.get("like")
                if like:
                    read = os.path.join(work, "like.dng")
                    with open(read, "wb") as f:
                        f.write(like[1])
                try:
                    outputs = [getattr(references, t)(read, stage, options)
                               for t in (("libraw", "dng_validate") if tool == "both" else (tool,))]
                    if "bare" in options:
                        with open(bare, "wb") as f:
                            f.write(options["bare"])
                        if references.dng_validate(bare, stage, options) == outputs[0]:
                            failures.append(f"{name} {stage}: the opcode changes nothing")
                        twin = opcode_hashes.setdefault(hashlib.sha256(outputs[0]).hexdigest(), name)
                        if twin != name:
                            failures.append(f"{name} {stage}: the same reference as {twin}")
                except RawError as error:
                    failures.append(f"{name} {stage}: {error}")
                    continue
                if len(outputs) == 2 and outputs[0] != outputs[1]:
                    failures.append(f"{name} {stage}: LibRaw and dng_validate differ "
                                    f"({outputs[0][:20]!r} against {outputs[1][:20]!r})")
                named = {key: options[key] for key in ("method", "gains") if key in options}
                suffix = "-".join([stage, *named.values()])
                file = f"references/{name}.{suffix}{'.json' if stage == 'facts' else ''}"
                with open(os.path.join(out, file), "wb") as f:
                    f.write(outputs[0])
                entry["stages"].append({"stage": stage, "tool": tool, "file": file,
                                        "sha256": hashlib.sha256(outputs[0]).hexdigest(),
                                        "tolerance": options.get("tolerance", 0),
                                        **named, **({"like": like[0]} if like else {})})
    if failures:
        raise RawError("\n".join(failures))
    with open(os.path.join(out, "cases.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump({"schemaVersion": 1, "generator": "tools/conformance/raw_generate.py", "cases": listing}, f, indent=2)
        f.write("\n")
    return listing


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true", help="regenerate into a temporary folder and compare")
    parser.add_argument("--only", help="only the cases whose id holds this text (needs --out)")
    parser.add_argument("--out", default=TARGET)
    parser.add_argument("--inputs", action="store_true", help="print the files of other corpora the cases hold streams of")
    args = parser.parse_args()
    if args.inputs:
        corpora = "tests/assets/verification/conformance"
        print("\n".join([f"{corpora}/jpeg/cases/{file}" for _, file, *_ in LOSSY] + [f"{corpora}/tiff/cases/{TWELVE_BITS}"]))
        return 0
    if args.only and args.out == TARGET:
        parser.error("--only writes a part of the set: give --out")
    try:
        if args.check:
            with tempfile.TemporaryDirectory() as fresh:
                generate(fresh, None)
                with open(os.path.join(fresh, "cases.json")) as a, open(os.path.join(TARGET, "cases.json")) as b:
                    if a.read() != b.read():
                        raise RawError("cases.json differs from a fresh run")
            return 0
        listing = generate(args.out, args.only)
        if os.path.abspath(args.out) != TARGET:
            shutil.copyfile(raw_build.SOURCE, os.path.join(args.out, "source.json"))
        total = sum(os.path.getsize(os.path.join(root, f)) for root, _, files in os.walk(args.out) for f in files)
        print(f"{len(listing)} cases, {total / 1e6:.1f} MB")
        return 0
    except RawError as error:
        print(f"::error::{error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
