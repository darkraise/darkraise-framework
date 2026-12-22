#!/usr/bin/env python3
"""Writes the files and rows of a TIFF conformance corpus.

tiff_generate.py --set commit|full --tool <tiff_reference> --libtiff <tiff-4.7.1.tar.gz> --pics <pics-3.8.0.tar.gz>
                 --out <dir> --rows <rows.json> [--marks <marks.json>]

The commit set (conformance/tiff) is a matrix that tiff_reference writes through libtiff: every supported pair of
compression and layout, each bit depth, sample format, photometric and predictor, both byte orders, both Deflate
codes, BigTIFF, pages and FillOrder 2, plus files libtiff does not write, made by editing a written file's
directory or segment bytes (damaged fax, JPEG and other segments, a damaged directory, the refusals of D15). Beside
the matrix come the depth/ pictures of pics-3.8.0 (public domain) and libtiff's test/images of at most 300,000
pixels. The full set (conformance/tiff-full) holds every other picture and test image: their licence is not stated,
so they are regenerated from the pinned archives, never committed.

Every case is decoded by tiff_reference into references/, and a matrix case must get the outcome, the diagnostics
and the damage it was built for. <rows.json> receives the manifest's case rows, sorted by id; generate.py writes the
manifest around them. A decode row is pending on the frozen register's TIFF row unless <marks.json> (the committed
manifest's marks, {id: mark or null}) says otherwise. Before writing anything, the commit set's decodes of the
classes libtiff's TIFFReadRGBAImageOriented reads are compared with that reader (decision D16), per class.
"""

import argparse
import hashlib
import json
import os
import shutil
import struct
import subprocess
import sys
import tarfile
import tempfile

REGISTER = "docs/dforge/registers/2026-11-24-m5-pdf-write-tiff.md#3"
PUBLIC_PIXELS = 300_000
CASE_TIMEOUT_SECONDS = 120
W, H = 37, 23
FAX_W, FAX_H = 200, 40

FAX_DAMAGED, JPEG_DAMAGED, DIRECTORY_DAMAGED = "tiff.fax-damaged", "tiff.jpeg-damaged", "tiff.directory-damaged"

# Compression codes by name.
NONE, CCITTRLE, G3, G4, LZW, JPEG, DEFLATE, PACKBITS, DEFLATE_OLD = 1, 2, 3, 4, 5, 7, 8, 32773, 32946
COMPRESSION_GROUP = {NONE: "compression-none", PACKBITS: "compression-packbits", LZW: "compression-lzw",
                     DEFLATE: "compression-deflate-8", DEFLATE_OLD: "compression-deflate-32946",
                     JPEG: "compression-jpeg"}

# The classes TIFFReadRGBAImageOriented reads, by D16, and the delivered difference each allows (of 255).
RGBA_CLASSES = {
    **{f"gray-{b}": 1 for b in (1, 2, 4, 8, 16)},
    **{f"palette-{b}": 0 for b in (1, 2, 4, 8)},
    "rgb-8": 1, "rgb-16": 1, "cmyk-8": 1,
    **{f"ycbcr-{h}{v}": 1 for h, v in ((1, 1), (1, 2), (2, 1), (2, 2), (4, 1), (4, 2), (4, 4))},
}


class GenerateError(Exception):
    pass


# ------------------------------------------------------------------ patterns


def mix(*values):
    """A 32-bit hash of the values: the corpus's only source of noise, so every run writes the same bytes."""
    x = 0x811C9DC5
    for v in values:
        x ^= v & 0xFFFFFFFF
        x = (x * 0x01000193) & 0xFFFFFFFF
        x ^= x >> 13
        x = (x * 0x5BD1E995) & 0xFFFFFFFF
        x ^= x >> 15
    return x


def seed_of(text):
    return int.from_bytes(hashlib.sha256(text.encode()).digest()[:4], "little")


def int_pattern(seed, bits, width, height):
    """Samples over the whole range: a gradient with noise, every fifth diagonal random, the first pixel 0 and the
    second the largest value."""
    top = (1 << bits) - 1
    span = width * 5 + height * 3 + 3 * 11

    def sample(x, y, c):
        if y == 0 and x < 2:
            return 0 if x == 0 else top
        noise = mix(seed, x, y, c)
        if (x + y + c) % 5 == 0:
            return noise & top
        grad = ((x * 5 + y * 3 + c * 11) * top) // span
        return (grad + ((noise & top) >> 3)) & top

    return sample


FLOAT32_SPECIAL = (0x00000000, 0x80000000, 0x3F800000, 0x3F000000, 0xBFC00000, 0x7F7FFFFF, 0x00000001, 0x00800000,
                   0x7F800000, 0xFF800000, 0x477FE000, 0xC0000000)
FLOAT24_SPECIAL = (0x000000, 0x800000, 0x3F0000, 0x3E0000, 0xBF8000, 0x7EFFFF, 0x000001, 0x010000, 0x7F0000,
                   0xFF0000, 0x4E0000, 0xC00000)
FLOAT16_SPECIAL = (0x0000, 0x8000, 0x3C00, 0x3800, 0xBE00, 0x7BFF, 0x0001, 0x0400, 0x7C00, 0xFC00, 0x03FF, 0xC000)


def float_pattern(seed, bits, width, height, unit=False):
    """Float bit patterns: zeros, ones, extremes, subnormals and infinities, then a signed gradient with noise in the
    low mantissa bits. With unit, multiples of 2^-10 in 0 to 1 only, so that 1 - v is exact at every width."""
    special = {16: FLOAT16_SPECIAL, 24: FLOAT24_SPECIAL, 32: FLOAT32_SPECIAL}[bits]

    def sample(x, y, c):
        if unit:
            k = (x * 7 + y * 11 + c * 5 + mix(seed, x, y, c) % 3) % 1025
            return encode_float(k / 1024.0, bits)
        index = y * width + x
        if index < len(special):
            return special[(index + c) % len(special)]
        value = ((x * 3 + y * 5 + c * 7) / (width * 3 + height * 5 + 14)) * 4.0 - 1.0
        bits_value = encode_float(value, bits)
        return bits_value ^ (mix(seed, x, y, c) & 0x7)

    return sample


def encode_float(value, bits):
    if bits == 32:
        return struct.unpack("<I", struct.pack("<f", value))[0]
    if bits == 16:
        return struct.unpack("<H", struct.pack("<e", value))[0]
    f32 = struct.unpack("<I", struct.pack("<f", value))[0]
    sign, exp, man = f32 >> 31, (f32 >> 23) & 0xFF, f32 & 0x7FFFFF
    if exp == 0:
        return sign << 23
    e = exp - 127 + 63
    if e <= 0:
        return sign << 23
    return sign << 23 | e << 16 | man >> 7


# ------------------------------------------------------------------- packing


def pack(width, height, samples, bits, sample, planar=False):
    """Rows of samples as libtiff's write calls take them: 8, 16, 24 and 32-bit samples whole, little-endian (the
    host's order; libtiff swaps them for a big-endian file), every other depth packed most significant bit first,
    each row padded to a byte. Planar data is one such image per sample."""
    def rows(channels):
        out = bytearray()
        for y in range(height):
            if bits in (8, 16, 24, 32):
                n = bits // 8
                for x in range(width):
                    for c in channels:
                        out += sample(x, y, c).to_bytes(n, "little")
                continue
            acc = filled = 0
            for x in range(width):
                for c in channels:
                    acc = (acc << bits) | sample(x, y, c)
                    filled += bits
                    while filled >= 8:
                        filled -= 8
                        out.append((acc >> filled) & 0xFF)
                    acc &= (1 << filled) - 1
            if filled:
                out.append((acc << (8 - filled)) & 0xFF)
        return out

    if planar:
        return b"".join(bytes(rows([c])) for c in range(samples))
    return bytes(rows(range(samples)))


def ycbcr_units(seed, width, height, h, v):
    """Raw subsampled YCbCr data units, unit rows top to bottom: h*v luma samples, then Cb and Cr."""
    out = bytearray()
    for uy in range((height + v - 1) // v):
        for ux in range((width + h - 1) // h):
            for j in range(v):
                for i in range(h):
                    x, y = ux * h + i, uy * v + j
                    out.append((x * 6 + y * 9 + (mix(seed, x, y) & 31)) & 0xFF)
            out.append((ux * 23 + uy * 7 + (mix(seed, ux, uy, 1) & 15)) & 0xFF)
            out.append((255 - ux * 17 + uy * 13 + (mix(seed, ux, uy, 2) & 15)) & 0xFF)
    return bytes(out)


def fax_rows(seed, width, height, long_runs=False):
    """A bilevel picture of runs: each row follows the one above with small moves (vertical modes), with short,
    medium and long runs, and on wide pictures runs past 2560 (the extended makeup codes)."""
    rows, previous = [], None
    for y in range(height):
        if previous is None or mix(seed, y) % 7 == 0:
            edges, x = [], 0
            while x < width:
                r = mix(seed, y, x)
                length = 1 + r % 12 if r % 4 else 30 + r % 200
                if long_runs and r % 9 == 0:
                    length = 2600 + r % 200
                x += length
                edges.append(min(x, width))
        else:
            edges = []
            for k, e in enumerate(previous):
                e += (mix(seed, y, k) % 5) - 2
                edges.append(max(1, min(e, width)))
            edges = sorted(set(edges))
            if edges[-1] != width:
                edges.append(width)
        previous = edges
        row = [0] * width
        start, colour = 0, 0
        for e in edges:
            for x in range(start, e):
                row[x] = colour
            start, colour = e, 1 - colour
        rows.append(row)
    return lambda x, y, c: rows[y][x]


# -------------------------------------------------------------- the IFD editor

TYPE_SIZES = {1: 1, 2: 1, 3: 2, 4: 4, 5: 8, 6: 1, 7: 1, 8: 2, 9: 4, 10: 8, 11: 4, 12: 8, 13: 4, 16: 8, 17: 8, 18: 8}
TYPE_CODES = {1: "B", 3: "H", 4: "I", 7: "B", 16: "Q"}


class Tiff:
    """A written TIFF file whose directories can be read and replaced: an edited directory is written at the end of
    the file and the pointer to it moved, so every offset the old one held stays valid."""

    def __init__(self, data):
        self.data = bytearray(data)
        self.e = "<" if data[:2] == b"II" else ">"
        self.big = struct.unpack(self.e + "H", data[2:4])[0] == 43
        self.word = "Q" if self.big else "I"

    def first_pointer(self):
        return 8 if self.big else 4

    def pointer_at(self, at):
        return struct.unpack_from(self.e + self.word, self.data, at)[0]

    def directories(self):
        """[(offset, offset of the pointer that names it)] along the main chain."""
        out, at, seen = [], self.first_pointer(), set()
        while True:
            offset = self.pointer_at(at)
            if offset == 0 or offset in seen or offset >= len(self.data):
                return out
            seen.add(offset)
            out.append((offset, at))
            count = struct.unpack_from(self.e + ("Q" if self.big else "H"), self.data, offset)[0]
            at = offset + (8 + count * 20 if self.big else 2 + count * 12)

    def entries(self, index):
        offset = self.directories()[index][0]
        count = struct.unpack_from(self.e + ("Q" if self.big else "H"), self.data, offset)[0]
        out = {}
        for i in range(count):
            at = offset + (8 + i * 20 if self.big else 2 + i * 12)
            if self.big:
                tag, kind, n = struct.unpack_from(self.e + "HHQ", self.data, at)
                field = bytes(self.data[at + 12:at + 20])
            else:
                tag, kind, n = struct.unpack_from(self.e + "HHI", self.data, at)
                field = bytes(self.data[at + 8:at + 12])
            out[tag] = (kind, n, field)
        return out

    def values(self, index, tag):
        kind, n, field = self.entries(index)[tag]
        size = TYPE_SIZES[kind] * n
        raw = field[:size] if size <= len(field) else self.data[self.unpack_word(field):self.unpack_word(field) + size]
        return list(struct.unpack(self.e + TYPE_CODES[kind] * n, raw))

    def unpack_word(self, field):
        return struct.unpack(self.e + self.word, field)[0]

    def edit(self, index, set_values=None, remove=()):
        """Replaces directory index: the tags of set_values ({tag: (type, [values])}) set, those of remove dropped."""
        entries = {t: v for t, v in self.entries(index).items() if t not in remove}
        inline = 8 if self.big else 4
        for tag, (kind, values) in (set_values or {}).items():
            raw = struct.pack(self.e + TYPE_CODES[kind] * len(values), *values)
            if len(raw) <= inline:
                field = raw + b"\0" * (inline - len(raw))
            else:
                self.align()
                field = struct.pack(self.e + self.word, len(self.data))
                self.data += raw
            entries[tag] = (kind, len(values), field)
        offset, pointer = self.directories()[index]
        count = struct.unpack_from(self.e + ("Q" if self.big else "H"), self.data, offset)[0]
        next_at = offset + (8 + count * 20 if self.big else 2 + count * 12)
        following = self.pointer_at(next_at)
        self.align()
        start = len(self.data)
        self.data += struct.pack(self.e + ("Q" if self.big else "H"), len(entries))
        for tag in sorted(entries):
            kind, n, field = entries[tag]
            self.data += struct.pack(self.e + ("HHQ" if self.big else "HHI"), tag, kind, n) + field
        self.data += struct.pack(self.e + self.word, following)
        struct.pack_into(self.e + self.word, self.data, pointer, start)

    def set_next(self, index, value):
        offset = self.directories()[index][0]
        count = struct.unpack_from(self.e + ("Q" if self.big else "H"), self.data, offset)[0]
        struct.pack_into(self.e + self.word, self.data, offset + (8 + count * 20 if self.big else 2 + count * 12), value)

    def align(self):
        while len(self.data) % (8 if self.big else 2):
            self.data += b"\0"


def word_type(tiff):
    return 16 if tiff.big else 4


# ------------------------------------------------------------------- the cases


class Case:
    """One matrix case: its pages ({key: value} specs with their data), the file's byte order and form, an edit of
    the written file, the outcome and warnings the codec must give, the libtiff diagnostics it may print, the
    damage the tool must report and the D16 class it belongs to."""

    def __init__(self, case_id, groups, pages, order="le", bigtiff=False, patch=None, outcome="decode",
                 warnings=(), allow=(), damage=None, rgba=None):
        self.id, self.groups, self.pages = case_id, sorted(set(groups)), pages
        self.order, self.bigtiff, self.patch, self.outcome = order, bigtiff, patch, outcome
        self.warnings, self.allow, self.damage, self.rgba = list(warnings), tuple(allow), damage, rgba


def page(width, height, bits, samples, photometric, data, compression=NONE, sample_format=1, planar=1, rows=None,
         tile=None, **extra):
    spec = {"width": width, "height": height, "bits": bits, "samples": samples, "format": sample_format,
            "photometric": photometric, "planar": planar, "compression": compression}
    if tile:
        spec["tile"] = f"{tile[0]} {tile[1]}"
    else:
        spec["rows"] = rows or 8
    spec.update(extra)
    return spec, data


def depth_group(model, bits, sample_format=1):
    if sample_format == 3:
        return f"d3-float{bits}"
    if sample_format == 2:
        return "d3-signed"
    if model == "palette":
        return "d3-palette"
    if bits <= 8:
        return f"d3-{model}-1-8"
    if bits <= 16:
        return f"d3-{model}-9-16"
    return "d3-uint-17-32"


def layout_groups(spec, order="le", bigtiff=False):
    groups = ["layout-tiles" if "tile" in spec else "layout-strips", f"order-{order}",
              "layout-planar" if spec["planar"] == 2 and spec["samples"] > 1 else "layout-chunky"]
    if "rows" in spec and spec["rows"] >= spec["height"]:
        groups.append("layout-single-strip")
    if bigtiff:
        groups.append("bigtiff")
    if spec.get("fill") == 2:
        groups.append("fill-order-2")
    return groups


def simple(case_id, model, bits, sample_format=1, photometric=None, compression=NONE, planar=1, order="le",
           bigtiff=False, rows=8, tile=None, extra=(), samples=None, alpha=None, groups=(), rgba=None, width=W,
           height=H, unit=False, **keys):
    """A gray, RGB or CMYK case of the pattern: alpha is None, 'straight', 'premultiplied' or the ExtraSamples
    list for extra samples."""
    colours = {"gray": 1, "rgb": 3, "cmyk": 4}[model]
    if photometric is None:
        photometric = {"gray": 1, "rgb": 2, "cmyk": 5}[model]
    extras = list(extra)
    if alpha == "straight":
        extras = [2]
    elif alpha == "premultiplied":
        extras = [1]
    count = samples or colours + len(extras)
    seed = seed_of(case_id)
    if sample_format == 3:
        sample = float_pattern(seed, bits, width, height, unit=unit)
    else:
        base = int_pattern(seed, bits, width, height)
        sample = base
        if alpha == "premultiplied" and sample_format == 1:
            top = (1 << bits) - 1

            def sample(x, y, c, base=base, top=top):
                a = base(x, y, colours)
                if c == colours:
                    return a
                return base(x, y, c) * a // top

    data = pack(width, height, count, bits, sample, planar=planar == 2)
    spec_keys = dict(keys)
    if extras:
        spec_keys["extra"] = ",".join(str(e) for e in extras)
    spec, payload = page(width, height, bits, count, photometric, data, compression, sample_format, planar,
                         rows=rows, tile=tile, **spec_keys)
    all_groups = [depth_group(model, bits, sample_format), f"depth-{bits}", COMPRESSION_GROUP.get(compression, ""),
                  *layout_groups(spec, order, bigtiff), *groups]
    if photometric == 0:
        all_groups.append("d3-white-is-zero")
    if alpha in ("straight", "premultiplied"):
        all_groups.append(f"alpha-{alpha}")
    return Case(case_id, [g for g in all_groups if g], [(spec, payload)], order=order, bigtiff=bigtiff, rgba=rgba)


def palette_case(case_id, bits, narrow=False, compression=NONE, extra=False, groups=()):
    entries = 1 << bits
    seed = seed_of(case_id)
    if narrow:
        colours = [[(i * 37 + k * 85 + mix(seed, i, k)) & 0xFF for i in range(entries)] for k in range(3)]
    else:
        colours = [[((i * 0x9E37 + k * 0x5555 + mix(seed, i, k)) & 0xFFFF) | (0x100 if i % 3 == 0 else 0)
                    for i in range(entries)] for k in range(3)]
    colormap = b"".join(struct.pack("<H", v) for k in range(3) for v in colours[k])
    base = int_pattern(seed, bits, W, H)
    count = 2 if extra else 1
    data = pack(W, H, count, bits, base)
    keys = {"colormap": colormap}
    if extra:
        keys["extra"] = "2"
    spec, payload = page(W, H, bits, count, 3, data, compression, **keys)
    all_groups = ["d3-palette", f"depth-{bits}", COMPRESSION_GROUP[compression], *layout_groups(spec), *groups]
    if extra:
        all_groups.append("alpha-dropped")
    rgba = f"palette-{bits}" if bits in (1, 2, 4, 8) and not extra else None
    return Case(case_id, all_groups, [(spec, payload)], rgba=rgba)


def lab_case(case_id, bits, icc=False, planar=1, compression=NONE, order="le", extra=False):
    seed = seed_of(case_id)
    base = int_pattern(seed, bits, W, H)
    count = 4 if extra else 3
    data = pack(W, H, count, bits, base, planar=planar == 2)
    keys = {"extra": "2"} if extra else {}
    spec, payload = page(W, H, bits, count, 9 if icc else 8, data, compression, planar=planar, **keys)
    groups = [f"d3-{'icc' if icc else 'cie'}lab-{bits}", f"depth-{bits}", COMPRESSION_GROUP[compression],
              *layout_groups(spec, order)]
    if extra:
        groups.append("alpha-dropped")
    return Case(case_id, groups, [(spec, payload)], order=order)


def ycbcr_case(case_id, h, v, compression=NONE, tile=None, width=W, height=H, planar=1, coefficients=None, refbw=None,
               order="le"):
    seed = seed_of(case_id)
    keys = {"subsampling": f"{h} {v}"}
    if coefficients:
        keys["coefficients"] = coefficients
    if refbw:
        keys["refbw"] = refbw
    if planar == 2:
        data = pack(width, height, 3, 8, int_pattern(seed, 8, width, height), planar=True)
    else:
        data = ycbcr_units(seed, width, height, h, v)
        if h * v > 1:
            keys["units"] = 1
    rows = None if tile else max(v, 8 // v * v)
    spec, payload = page(width, height, 8, 3, 6, data, compression, planar=planar, rows=rows, tile=tile, **keys)
    rgba = f"ycbcr-{h}{v}" if f"ycbcr-{h}{v}" in RGBA_CLASSES else None
    groups = ["d3-ycbcr", "depth-8", COMPRESSION_GROUP[compression], *layout_groups(spec, order), f"ycbcr-{h}x{v}"]
    return Case(case_id, groups, [(spec, payload)], order=order, rgba=rgba)


def jpeg_case(case_id, model, bits=8, subsampling=(2, 2), tile=None, planar=1, quality=75, tables=None, order="le",
              bigtiff=False, photometric=None, width=40, height=23, rows=16):
    seed = seed_of(case_id)
    keys = {"quality": quality}
    if tables is not None:
        keys["tablesmode"] = tables
    smooth = lambda x, y, c: (((x * (40 + 25 * c)) // width + (y * (60 - 15 * c)) // height) * ((1 << bits) - 1)
                              // 100 + (mix(seed, x // 4, y // 4, c) & ((1 << bits) // 16 - 1))) & ((1 << bits) - 1)
    if model == "ycbcr" and planar == 1:
        data = pack(width, height, 3, bits, smooth)
        keys.update(colormode=1, subsampling=f"{subsampling[0]} {subsampling[1]}")
        spec, payload = page(width, height, bits, 3, 6, data, JPEG, rows=rows, tile=tile, **keys)
    elif model == "ycbcr":
        data = pack(width, height, 3, bits, smooth, planar=True)
        keys["subsampling"] = "1 1"
        spec, payload = page(width, height, bits, 3, 6, data, JPEG, planar=2, rows=rows, tile=tile, **keys)
    else:
        count = {"gray": 1, "rgb": 3, "cmyk": 4}[model]
        if photometric is None:
            photometric = {"gray": 1, "rgb": 2, "cmyk": 5}[model]
        data = pack(width, height, count, bits, smooth, planar=planar == 2)
        spec, payload = page(width, height, bits, count, photometric, data, JPEG, planar=planar, rows=rows, tile=tile,
                             **keys)
    groups = ["compression-jpeg", f"depth-{bits}", *layout_groups(spec, order, bigtiff)]
    if model == "ycbcr" and planar == 1:
        groups.append("d3-jpeg-ycbcr")
    elif model == "ycbcr":
        groups.append("d3-ycbcr")
    else:
        groups.append(depth_group(model, 8))
    if bits == 12:
        groups.append("d3-jpeg-12")
    if photometric == 0:
        groups.append("d3-white-is-zero")
    return Case(case_id, groups, [(spec, payload)], order=order, bigtiff=bigtiff)


def fax_case(case_id, compression, width=FAX_W, height=FAX_H, rows=None, tile=None, photometric=0, fill=None,
             long_runs=False, **keys):
    sample = fax_rows(seed_of(case_id), width, height, long_runs)
    data = pack(width, height, 1, 1, sample)
    if fill:
        keys["fill"] = fill
    spec, payload = page(width, height, 1, 1, photometric, data, compression, rows=rows or height, tile=tile, **keys)
    names = {CCITTRLE: "compression-ccitt-rle", G4: "compression-g4"}
    groups = ["d3-gray-1-8", "depth-1", *layout_groups(spec)]
    if compression == G3:
        t4 = keys.get("t4options", 0)
        groups.append("compression-g3-2d" if t4 & 1 else "compression-g3-1d")
        if t4 & 4:
            groups.append("compression-g3-eol-aligned")
    else:
        groups.append(names[compression])
    if photometric == 0:
        groups.append("d3-white-is-zero")
    return Case(case_id, groups, [(spec, payload)])


# ------------------------------------------------------------------- the edits


def strip_offsets(tiff, index=0):
    tag = 324 if 324 in tiff.entries(index) else 273
    return tiff.values(index, tag), tag


def strip_counts(tiff, index=0):
    tag = 325 if 325 in tiff.entries(index) else 279
    return tiff.values(index, tag), tag


def cut_segment(k, fraction=0.5):
    """Cuts segment k's byte count to a fraction of it."""
    def edit(tiff):
        counts, tag = strip_counts(tiff)
        counts[k] = max(1, int(counts[k] * fraction))
        tiff.edit(0, {tag: (word_type(tiff), counts)})
    return edit


def flip_bytes(k, positions):
    """Flips the bits of segment k's bytes at the given fractions of its length."""
    def edit(tiff):
        offsets, _ = strip_offsets(tiff)
        counts, _ = strip_counts(tiff)
        for fraction in positions:
            at = offsets[k] + int(counts[k] * fraction)
            tiff.data[at] ^= 0xFF
    return edit


def set_tags(values, remove=()):
    def edit(tiff):
        tiff.edit(0, values, remove)
    return edit


def short(*values):
    return (3, list(values))


def long_(*values):
    return (4, list(values))


def matrix():
    cases = []
    add = cases.append

    # Each depth of unsigned gray, and the classes of D3 at a few depths each.
    for bits in range(1, 33):
        add(simple(f"gray-u{bits:02d}", "gray", bits, rgba=f"gray-{bits}" if bits in (1, 2, 4, 8, 16) else None))
    for bits in (1, 2, 4, 8, 12, 16, 24, 32):
        add(simple(f"gray-w{bits:02d}", "gray", bits, photometric=0,
                   rgba=f"gray-{bits}" if bits in (1, 2, 4, 8, 16) else None))
    for bits in (4, 8, 12, 16, 24, 32):
        add(simple(f"gray-s{bits:02d}", "gray", bits, sample_format=2))
    add(simple("gray-s08-white", "gray", 8, sample_format=2, photometric=0))
    for bits in (16, 24, 32):
        add(simple(f"gray-f{bits}", "gray", bits, sample_format=3))
        add(simple(f"gray-f{bits}-white", "gray", bits, sample_format=3, photometric=0, unit=True))
    for bits in (1, 2, 4, 5, 8, 10, 12, 16, 24, 32):
        add(simple(f"rgb-u{bits:02d}", "rgb", bits, rgba=f"rgb-{bits}" if bits in (8, 16) else None))
    for bits in (8, 16):
        add(simple(f"rgb-s{bits:02d}", "rgb", bits, sample_format=2))
    for bits in (16, 24, 32):
        add(simple(f"rgb-f{bits}", "rgb", bits, sample_format=3))
    for bits in (1, 4, 8, 12, 16):
        add(simple(f"cmyk-u{bits:02d}", "cmyk", bits, rgba="cmyk-8" if bits == 8 else None))
    add(simple("cmyk-s08", "cmyk", 8, sample_format=2))
    add(simple("cmyk-u08-extra", "cmyk", 8, alpha="straight", groups=["alpha-dropped"]))
    add(simple("cmyk-u08-planar", "cmyk", 8, planar=2, compression=LZW))

    # Palettes.
    for bits in (1, 2, 4, 8, 12, 16):
        add(palette_case(f"palette-{bits:02d}", bits))
    add(palette_case("palette-08-narrow", 8, narrow=True))
    add(palette_case("palette-04-extra", 4, extra=True))
    add(palette_case("palette-08-lzw", 8, compression=LZW))

    # Alpha (D5).
    for model in ("gray", "rgb"):
        for bits in (8, 16):
            for kind in ("straight", "premultiplied"):
                add(simple(f"{model}-a{bits:02d}-{kind}", model, bits, alpha=kind, compression=LZW))
    add(simple("rgb-a32-premultiplied", "rgb", 32, alpha="premultiplied"))
    add(simple("rgb-af32-straight", "rgb", 32, sample_format=3, alpha="straight"))
    add(simple("rgb-af32-premultiplied", "rgb", 32, sample_format=3, alpha="premultiplied"))
    add(simple("rgb-af16-straight", "rgb", 16, sample_format=3, alpha="straight"))
    add(simple("gray-af16-premultiplied", "gray", 16, sample_format=3, alpha="premultiplied"))
    add(simple("gray-a08-white", "gray", 8, photometric=0, alpha="straight"))
    add(simple("rgb-a08-planar", "rgb", 8, alpha="straight", planar=2))
    add(simple("rgb-extra-unspecified", "rgb", 8, extra=[0], groups=["alpha-unspecified"]))
    missing = simple("rgb-extra-missing", "rgb", 8, samples=4, groups=["alpha-unspecified"])
    missing.allow = ("Sum of Photometric type-related color channels",)
    add(missing)
    add(simple("rgb-extra-second-alpha", "rgb", 8, extra=[0, 2], groups=["alpha-straight"]))
    add(simple("rgb-extra-two-alphas", "rgb", 8, extra=[2, 1], groups=["alpha-straight"]))

    # Lab.
    for bits in (8, 16):
        add(lab_case(f"cielab-{bits:02d}", bits))
        add(lab_case(f"icclab-{bits:02d}", bits, icc=True))
    add(lab_case("cielab-16-lzw-be", 16, compression=LZW, order="be"))
    add(lab_case("cielab-08-planar", 8, planar=2))
    add(lab_case("cielab-08-extra", 8, extra=True))

    # YCbCr through libtiff's tables.
    for h, v in ((1, 1), (1, 2), (2, 1), (2, 2), (4, 1), (4, 2), (4, 4), (1, 4), (2, 4)):
        add(ycbcr_case(f"ycbcr-{h}x{v}", h, v))
    add(ycbcr_case("ycbcr-2x2-lzw", 2, 2, compression=LZW))
    add(ycbcr_case("ycbcr-2x2-tiles", 2, 2, tile=(16, 16)))
    add(ycbcr_case("ycbcr-4x2-deflate-be", 4, 2, compression=DEFLATE, order="be"))
    add(ycbcr_case("ycbcr-planar", 1, 1, planar=2, compression=PACKBITS))
    add(ycbcr_case("ycbcr-2x1-rec709", 2, 1, coefficients="0.2126 0.7152 0.0722", refbw="16 235 128 240 128 240"))
    add(ycbcr_case("ycbcr-2x2-odd", 2, 2, width=13, height=7))

    # Each compression in each layout, both byte orders.
    names = {NONE: "none", PACKBITS: "packbits", LZW: "lzw", DEFLATE: "deflate", DEFLATE_OLD: "deflate32946"}
    for compression, name in names.items():
        add(simple(f"{name}-single-strip", "rgb", 8, compression=compression, rows=H))
        add(simple(f"{name}-strips", "rgb", 8, compression=compression))
        add(simple(f"{name}-tiles", "rgb", 8, compression=compression, rows=None, tile=(16, 16)))
        add(simple(f"{name}-planar-strips", "rgb", 8, compression=compression, planar=2))
        add(simple(f"{name}-planar-tiles", "rgb", 8, compression=compression, planar=2, rows=None, tile=(16, 16)))
        add(simple(f"{name}-strips-be", "rgb", 16, compression=compression, order="be"))
        add(simple(f"{name}-tiles-be", "rgb", 16, compression=compression, order="be", rows=None, tile=(32, 16)))
        add(simple(f"{name}-gray-u04", "gray", 4, compression=compression))
    add(simple("bigtiff-none", "gray", 8, bigtiff=True))
    add(simple("bigtiff-lzw-tiles", "rgb", 8, compression=LZW, bigtiff=True, rows=None, tile=(16, 16)))
    add(simple("bigtiff-deflate-be", "rgb", 16, compression=DEFLATE, bigtiff=True, order="be"))
    add(simple("bigtiff-planar-packbits", "rgb", 8, compression=PACKBITS, bigtiff=True, planar=2))
    for compression, name in ((NONE, "none"), (LZW, "lzw"), (PACKBITS, "packbits"), (DEFLATE, "deflate")):
        add(simple(f"fill2-{name}", "gray", 8, compression=compression, fill=2))
    add(simple("fill2-gray-u04", "gray", 4, fill=2))
    add(simple("orientation-6", "rgb", 8, orientation=6, groups=["orientation"]))

    # Predictors (D7).
    add(simple("pred2-u08-lzw", "rgb", 8, compression=LZW, predictor=2, groups=["predictor-2-8"]))
    add(simple("pred2-u16-lzw", "rgb", 16, compression=LZW, predictor=2, groups=["predictor-2-16"]))
    add(simple("pred2-u32-lzw", "gray", 32, compression=LZW, predictor=2, groups=["predictor-2-32"]))
    add(simple("pred2-s16-deflate", "gray", 16, sample_format=2, compression=DEFLATE, predictor=2,
               groups=["predictor-2-16"]))
    add(simple("pred2-f32-lzw", "gray", 32, sample_format=3, compression=LZW, predictor=2, groups=["predictor-2-32"]))
    add(simple("pred2-u08-deflate-tiles", "rgb", 8, compression=DEFLATE, predictor=2, rows=None, tile=(16, 16),
               groups=["predictor-2-8"]))
    add(simple("pred2-u16-deflate-be", "rgb", 16, compression=DEFLATE, predictor=2, order="be",
               groups=["predictor-2-16"]))
    add(simple("pred2-u08-planar-lzw", "rgb", 8, compression=LZW, predictor=2, planar=2, groups=["predictor-2-8"]))
    add(simple("pred2-rgba08-lzw", "rgb", 8, compression=LZW, predictor=2, alpha="straight", groups=["predictor-2-8"]))
    add(simple("pred2-u16-deflate32946", "gray", 16, compression=DEFLATE_OLD, predictor=2, groups=["predictor-2-16"]))
    add(simple("pred3-f16-lzw", "gray", 16, sample_format=3, compression=LZW, predictor=3, groups=["predictor-3-16"]))
    add(simple("pred3-f24-lzw", "gray", 24, sample_format=3, compression=LZW, predictor=3, groups=["predictor-3-24"]))
    add(simple("pred3-f32-lzw", "rgb", 32, sample_format=3, compression=LZW, predictor=3, groups=["predictor-3-32"]))
    add(simple("pred3-f32-deflate-be", "gray", 32, sample_format=3, compression=DEFLATE, predictor=3, order="be",
               groups=["predictor-3-32"]))
    add(simple("pred3-f24-deflate-be", "rgb", 24, sample_format=3, compression=DEFLATE, predictor=3, order="be",
               groups=["predictor-3-24"]))
    add(simple("pred3-f32-tiles", "rgb", 32, sample_format=3, compression=LZW, predictor=3, rows=None,
               tile=(16, 16), groups=["predictor-3-32"]))
    add(simple("pred3-f16-planar", "rgb", 16, sample_format=3, compression=DEFLATE, predictor=3, planar=2,
               groups=["predictor-3-16"]))
    ignored = simple("pred2-on-none", "gray", 8, groups=["predictor-ignored"])
    ignored.patch = set_tags({317: short(2)})
    ignored.allow = ("Unknown field with tag 317",)
    add(ignored)
    for case_id, bits, sf, value in (("refuse-pred2-u04", 4, 1, 2), ("refuse-pred2-u24", 24, 1, 2),
                                     ("refuse-pred3-u16", 16, 1, 3)):
        refused = simple(case_id, "gray", bits, sample_format=sf, compression=LZW, groups=[f"refuse-predictor"])
        refused.patch, refused.outcome = set_tags({317: short(value)}), "refuse"
        add(refused)

    # CCITT (D8), MinIsWhite.
    add(fax_case("fax-rle", CCITTRLE))
    add(fax_case("fax-g3-1d", G3, t4options=0))
    add(fax_case("fax-g3-1d-aligned", G3, t4options=4))
    add(fax_case("fax-g3-2d", G3, t4options=1))
    add(fax_case("fax-g3-2d-aligned", G3, t4options=5))
    add(fax_case("fax-g4", G4, t6options=0))
    add(fax_case("fax-g4-tiles", G4, tile=(64, 16), t6options=0))
    add(fax_case("fax-g3-2d-tiles", G3, tile=(64, 16), t4options=1))
    add(fax_case("fax-g3-1d-tiles", G3, tile=(64, 16), t4options=0))
    add(fax_case("fax-rle-tiles", CCITTRLE, tile=(64, 16)))
    add(fax_case("fax-g3-2d-strips", G3, rows=8, t4options=1))
    add(fax_case("fax-g4-strips", G4, rows=16, t6options=0))
    add(fax_case("fax-g4-minisblack", G4, photometric=1, t6options=0))
    add(fax_case("fax-g4-wide", G4, width=2700, height=6, long_runs=True, t6options=0))
    add(fax_case("fax-g3-1d-wide", G3, width=2700, height=6, long_runs=True, t4options=0))
    add(fax_case("fax-g3-fill2", G3, fill=2, t4options=1))
    add(fax_case("fax-g4-fill2", G4, fill=2, t6options=0))
    noeol = fax_case("fax-g3-1d-noeol", G3, t4options=0, faxmode=3)
    noeol.groups = sorted(set(noeol.groups) | {"compression-g3-no-eol"})
    noeol.allow = ("without EOL",)
    add(noeol)
    for case_id, compression, keys, edit in (
            ("fax-g3-2d-cut", G3, {"t4options": 1}, cut_segment(0, 0.4)),
            ("fax-g4-cut", G4, {"t6options": 0}, cut_segment(0, 0.4)),
            ("fax-g3-1d-damaged", G3, {"t4options": 0}, flip_bytes(0, (0.3, 0.6))),
            ("fax-g3-2d-damaged", G3, {"t4options": 1}, flip_bytes(0, (0.35,))),
            ("fax-g4-damaged", G4, {"t6options": 0}, flip_bytes(0, (0.5,)))):
        damaged = fax_case(case_id, compression, **keys)
        damaged.patch, damaged.warnings, damaged.damage = edit, [FAX_DAMAGED], "fax"
        damaged.groups = sorted(set(damaged.groups) | {"damage-fax-cut" if "cut" in case_id else "damage-fax-line"})
        damaged.allow = ("",)
        add(damaged)

    # JPEG (D9).
    add(jpeg_case("jpeg-gray", "gray"))
    add(jpeg_case("jpeg-gray-tiles", "gray", tile=(16, 16)))
    add(jpeg_case("jpeg-gray-white", "gray", photometric=0))
    add(jpeg_case("jpeg-rgb", "rgb"))
    add(jpeg_case("jpeg-rgb-planar", "rgb", planar=2))
    add(jpeg_case("jpeg-rgb-planar-tiles", "rgb", planar=2, tile=(16, 16)))
    add(jpeg_case("jpeg-ycbcr-2x2", "ycbcr"))
    add(jpeg_case("jpeg-ycbcr-2x1", "ycbcr", subsampling=(2, 1)))
    add(jpeg_case("jpeg-ycbcr-1x1", "ycbcr", subsampling=(1, 1)))
    add(jpeg_case("jpeg-ycbcr-2x2-tiles", "ycbcr", tile=(16, 16)))
    add(jpeg_case("jpeg-ycbcr-2x2-q50", "ycbcr", quality=50))
    add(jpeg_case("jpeg-ycbcr-planar", "ycbcr", planar=2))
    add(jpeg_case("jpeg-cmyk", "cmyk"))
    # libtiff 4.7.1 writes a damaged second segment for 12-bit JPEG with JPEGTables (djpeg reads it as libtiff
    # does, with extraneous bytes before EOI), so the 12-bit cases hold complete streams.
    add(jpeg_case("jpeg-gray-12", "gray", bits=12, tables=0))
    add(jpeg_case("jpeg-rgb-12", "rgb", bits=12, tables=0))
    add(jpeg_case("jpeg-ycbcr-12", "ycbcr", bits=12, tables=0))
    add(jpeg_case("jpeg-no-tables", "ycbcr", tables=0))
    add(jpeg_case("jpeg-be", "ycbcr", order="be"))
    add(jpeg_case("bigtiff-jpeg", "gray", bigtiff=True))

    tall = jpeg_case("jpeg-last-strip-tall", "gray", height=32)
    tall.patch = set_tags({257: short(27)})
    tall.warnings, tall.allow, tall.damage = [JPEG_DAMAGED], ("JPEG strip size exceeds expected dimensions",), "jpeg"
    tall.groups.append("damage-jpeg-last-strip")
    add(tall)
    small = jpeg_case("jpeg-small-frame", "gray", width=40)
    small.patch = set_tags({256: short(48)})
    small.warnings, small.allow, small.damage = [JPEG_DAMAGED], ("Improper JPEG strip/tile size",), "jpeg"
    small.groups.append("damage-jpeg-small-frame")
    add(small)
    cut = jpeg_case("jpeg-cut", "ycbcr")
    cut.patch = cut_segment(0, 0.5)
    cut.warnings, cut.allow, cut.damage = [JPEG_DAMAGED], ("Premature end of JPEG",), "jpeg"
    cut.groups.append("damage-jpeg-cut")
    add(cut)
    for case_id, base, edit in (
            ("refuse-jpeg-components", "rgb", set_tags({277: short(1), 262: short(1), 258: short(8)})),
            ("refuse-jpeg-precision", "gray", set_tags({258: short(12)})),
            ("refuse-jpeg-tall-frame", "gray", set_tags({278: long_(8), 257: short(16)}))):
        refused = jpeg_case(case_id, base, height=32 if case_id.endswith("frame") else 23)
        refused.patch, refused.outcome = edit, "refuse"
        refused.groups.append("refuse-jpeg-malformed")
        add(refused)

    # Pages (D2).
    seed = seed_of("pages")
    colormap = b"".join(struct.pack("<H", (i * 4369 + k * 21845) & 0xFFFF) for k in range(3) for i in range(16))
    pages = [
        page(W, H, 8, 3, 2, pack(W, H, 3, 8, int_pattern(seed, 8, W, H)), LZW),
        page(20, 10, 16, 1, 1, pack(20, 10, 1, 16, int_pattern(seed + 1, 16, 20, 10)), NONE, rows=4),
        page(13, 17, 4, 1, 3, pack(13, 17, 1, 4, int_pattern(seed + 2, 4, 13, 17)), PACKBITS, colormap=colormap),
    ]
    add(Case("pages-3", ["multi-page", "layout-strips", "order-le", "d3-rgb-1-8", "d3-gray-9-16", "d3-palette"], pages))
    add(Case("pages-bigtiff-be", ["multi-page", "bigtiff", "order-be", "d3-gray-1-8"],
             [page(W, H, 8, 1, 1, pack(W, H, 1, 8, int_pattern(seed + 3, 8, W, H)), DEFLATE),
              page(11, 5, 8, 3, 2, pack(11, 5, 3, 8, int_pattern(seed + 4, 8, 11, 5)), LZW, tile=(16, 16))],
             order="be", bigtiff=True))
    damaged = Case("pages-damaged", ["multi-page", "damage-directory", "d3-gray-1-8"],
                   [page(W, H, 8, 1, 1, pack(W, H, 1, 8, int_pattern(seed + 5, 8, W, H))),
                    page(9, 9, 8, 1, 1, pack(9, 9, 1, 8, int_pattern(seed + 6, 8, 9, 9)))],
                   warnings=[DIRECTORY_DAMAGED], allow=("",), damage="directory")
    damaged.patch = lambda tiff: tiff.set_next(0, len(tiff.data) + 4096)
    add(damaged)

    # Strips without byte counts, derived for uncompressed data (D6).
    derived = simple("stripbytecounts-missing", "gray", 8, rows=H, groups=["derived-byte-counts"])
    derived.patch = set_tags({}, remove=(279,))
    derived.allow = ("StripByteCounts",)
    add(derived)

    # libtiff takes a single uncompressed strip's byte count that is zero, too small or past the file as bogus and
    # derives it as for a missing one.
    short_count = simple("stripbytecounts-short", "gray", 8, rows=H, groups=["derived-byte-counts"])
    short_count.patch, short_count.allow = cut_segment(0, 0.5), ("Bogus",)
    add(short_count)

    # Segments that end early or lie past the file (D10).
    for case_id, compression, rows in (("refuse-cut-none", NONE, 8), ("refuse-cut-packbits", PACKBITS, H),
                                       ("refuse-cut-lzw", LZW, H), ("refuse-cut-deflate", DEFLATE, H)):
        refused = simple(case_id, "rgb", 8, compression=compression, rows=rows, groups=["refuse-cut-segment"])
        refused.patch, refused.outcome = cut_segment(1 if rows == 8 else 0, 0.5), "refuse"
        add(refused)
    past = simple("refuse-strip-past-end", "gray", 8, groups=["refuse-cut-segment"])

    def beyond(tiff):
        offsets, tag = strip_offsets(tiff)
        offsets[1] = len(tiff.data) + 100000
        tiff.edit(0, {tag: (word_type(tiff), offsets)})

    past.patch, past.outcome = beyond, "refuse"
    add(past)

    # The refusals of D15 and D3.
    def refusal(case_id, edit=None, group=None, **keys):
        base = simple(case_id, keys.pop("model", "gray"), keys.pop("bits", 8), **keys)
        base.patch, base.outcome = edit, "refuse"
        base.groups = sorted(set(base.groups) | {group or case_id})
        base.rgba = None
        return base

    for value, label in ((6, "old-jpeg"), (32771, "ccitt-rle-w"), (32809, "thunderscan"), (32766, "next"),
                         (32908, "pixarlog"), (34676, "sgilog"), (34661, "jbig"), (34712, "jpeg2000"),
                         (34925, "lzma"), (50000, "zstd"), (50001, "webp"), (34887, "lerc"), (50002, "jpegxl")):
        add(refusal(f"refuse-compression-{label}", set_tags({259: short(value)})))
    for value, label in ((32844, "logl"), (32845, "logluv"), (10, "itulab"), (32803, "cfa"), (34892, "linearraw"),
                         (4, "mask")):
        add(refusal(f"refuse-photometric-{label}", set_tags({262: short(value)}), model="rgb"))
    add(refusal("refuse-64-bit", model="gray", bits=32, sample_format=3,
                edit=lambda tiff: tiff.edit(0, {258: short(64), 278: long_(4)})))
    add(refusal("refuse-complex-int", set_tags({339: short(5)}), bits=32))
    add(refusal("refuse-complex-float", set_tags({339: short(6)}), bits=32, sample_format=3))
    add(refusal("refuse-inkset", set_tags({332: short(2)}), model="cmyk"))
    add(refusal("refuse-bits-per-channel", set_tags({258: short(8, 8, 4)}), model="rgb"))
    add(refusal("refuse-float-cmyk", model="cmyk", bits=32, sample_format=3))
    add(refusal("refuse-cmyk-32", model="cmyk", bits=32, group="refuse-float-cmyk"))
    planar_sub = ycbcr_case("refuse-planar-subsampled-ycbcr", 1, 1, planar=2)
    planar_sub.patch, planar_sub.outcome, planar_sub.rgba = set_tags({530: short(2, 2)}), "refuse", None
    planar_sub.groups = sorted(set(planar_sub.groups) | {"refuse-planar-subsampled-ycbcr"})
    add(planar_sub)
    return cases


# ------------------------------------------------------------------ the tool


def write_case(tool, case, work):
    spec_lines = [f"order {case.order}", f"bigtiff {1 if case.bigtiff else 0}"]
    for i, (spec, data) in enumerate(case.pages):
        data_path = os.path.join(work, f"{case.id}-{i}.bin")
        with open(data_path, "wb") as f:
            f.write(data)
        spec_lines.append("page")
        for key, value in spec.items():
            if key == "colormap":
                map_path = os.path.join(work, f"{case.id}-{i}.map")
                with open(map_path, "wb") as f:
                    f.write(value)
                value = map_path
            spec_lines.append(f"{key} {value}")
        spec_lines.append(f"data {data_path}")
    spec_path = os.path.join(work, f"{case.id}.spec")
    with open(spec_path, "w", encoding="utf-8") as f:
        f.write("\n".join(spec_lines) + "\n")
    out = os.path.join(work, f"{case.id}.tif")
    run([tool, "--write", spec_path, out], f"write {case.id}")
    if case.patch:
        with open(out, "rb") as f:
            tiff = Tiff(f.read())
        case.patch(tiff)
        with open(out, "wb") as f:
            f.write(tiff.data)
    return out


def run(command, label):
    result = subprocess.run(command, capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS)
    if result.returncode != 0:
        raise GenerateError(f"{label}: exit {result.returncode}: {result.stderr.strip()}")
    return result


def decode(tool, path, prefix):
    """{"outcome", "message", "pages", "diags", "end"} from the tool's decode of path."""
    result = subprocess.run([tool, path, prefix], capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS)
    if result.returncode == 2:
        return {"outcome": "refuse", "message": result.stderr.strip()}
    if result.returncode not in (0, 3):
        raise GenerateError(f"tiff_reference {path}: exit {result.returncode}: {result.stderr.strip()}")
    pages, diags, end = [], [], ("chain", "")
    for line in result.stdout.splitlines():
        parts = line.split("\t")
        if parts[0] == "page":
            pages.append({"width": int(parts[2]), "height": int(parts[3]), "format": parts[4], "file": parts[5],
                          "channels": int(parts[6]), "damaged": parts[7] == "damaged"})
        elif parts[0] == "diag":
            diags.append((int(parts[1]), parts[2], parts[3]))
        elif parts[0] == "end":
            end = (parts[1], parts[2] if len(parts) > 2 else "")
    return {"outcome": "decode", "pages": pages, "diags": diags, "end": end,
            "later_refused": result.stderr.strip() if result.returncode == 3 else None}


def file_sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def read_pam(path):
    with open(path, "rb") as f:
        data = f.read()
    header, _, body = data.partition(b"ENDHDR\n")
    fields = dict(line.split(" ", 1) for line in header.decode().splitlines()[1:])
    return int(fields["WIDTH"]), int(fields["HEIGHT"]), int(fields["DEPTH"]), int(fields["MAXVAL"]), \
        fields["TUPLTYPE"], body


def refusal_exception(groups):
    """The portable codec's exception for a refusal: data that does not decode is malformed (D10), every other refusal
    names a feature the codec does not read (D15). A damaged JPEG segment names none yet: the codec still refuses JPEG
    compression itself."""
    if "refuse-jpeg-malformed" in groups:
        return None
    return "MalformedFileException" if "refuse-cut-segment" in groups else "UnsupportedFormatException"


def rows_for(case_id, input_path, result, tree, extension, groups, warnings=None):
    """The manifest row of a decoded or refused file, its files copied into tree."""
    name = f"cases/{case_id}{extension}"
    shutil.copyfile(input_path, os.path.join(tree, name))
    row = {"id": case_id, "input": name, "sha256": file_sha256(input_path), "outcome": result["outcome"]}
    if result["outcome"] == "refuse":
        exception = refusal_exception(groups)
        if exception:
            row["exception"] = exception
        row["referenceMessage"] = result["message"]
        row["groups"] = groups
        return row
    pages = result["pages"]
    if result.get("later_refused"):
        pages = pages[:1]
    multi = len(pages) > 1 and all(p["format"].startswith(("Gray", "Rgb")) and "Float" not in p["format"]
                                   and p["file"].endswith(".pam") for p in pages)
    if multi:
        frames = []
        for i, p in enumerate(pages):
            rel = f"references/{case_id}-{i}.pam"
            shutil.copyfile(p["file"], os.path.join(tree, rel))
            frames.append(rel)
        row.update(frames=frames, frameSha256=[file_sha256(os.path.join(tree, f)) for f in frames],
                   frameSizes=[[p["width"], p["height"]] for p in pages])
    else:
        p = pages[0]
        kind = os.path.splitext(p["file"])[1]
        rel = f"references/{case_id}{kind}"
        shutil.copyfile(p["file"], os.path.join(tree, rel))
        row.update(reference=rel, referenceSha256=file_sha256(os.path.join(tree, rel)))
        if kind == ".f32":
            row.update(width=p["width"], height=p["height"], channels=p["channels"])
    row["pixelFormat"] = pages[0]["format"]
    if warnings is not None:
        row["warnings"] = warnings
    row["groups"] = groups
    return row


def check_matrix_case(case, result):
    """Holds the tool's decode of a matrix case to what the case was built for."""
    if result["outcome"] != case.outcome:
        said = result.get("message") or f"{len(result['pages'])} pages"
        raise GenerateError(f"{case.id}: built to {case.outcome}, the reference gives {result['outcome']} ({said})")
    if case.outcome == "refuse":
        return
    if result.get("later_refused"):
        raise GenerateError(f"{case.id}: a later page is refused: {result['later_refused']}")
    if len(result["pages"]) != (1 if case.damage == "directory" else len(case.pages)):
        raise GenerateError(f"{case.id}: the reference reads {len(result['pages'])} pages of {len(case.pages)}")
    damaged = any(p["damaged"] for p in result["pages"])
    if damaged != (case.damage == "fax"):
        raise GenerateError(f"{case.id}: the reference reports fax damage {damaged}")
    if (result["end"][0] == "damaged") != (case.damage == "directory"):
        raise GenerateError(f"{case.id}: the chain ends {result['end']}")
    for _, kind, text in result["diags"]:
        if not any(allowed in text for allowed in case.allow):
            raise GenerateError(f"{case.id}: unexpected libtiff {kind}: {text}")
    if case.damage == "jpeg" and not any(case.allow[0] in text for _, _, text in result["diags"]):
        raise GenerateError(f"{case.id}: libtiff did not report the JPEG damage ({case.allow[0]})")


# ------------------------------------------------------------- the cross-check


def rgba_check(tool, cases, inputs, references, work):
    """D16: every class TIFFReadRGBAImageOriented reads has a case, and each such case's reference agrees with that
    reader within its class's difference."""
    by_class = {name: [] for name in RGBA_CLASSES}
    for case in cases:
        if case.rgba:
            by_class[case.rgba].append(case)
    for name, members in by_class.items():
        if not members:
            raise GenerateError(f"D16 cross-check: no case of class {name}")
        allowed = RGBA_CLASSES[name]
        for case in members:
            out = os.path.join(work, f"{case.id}-rgba.pam")
            result = subprocess.run([tool, "--rgba", inputs[case.id], out], capture_output=True, text=True,
                                    timeout=CASE_TIMEOUT_SECONDS)
            if result.returncode != 0:
                raise GenerateError(f"D16 cross-check: TIFFReadRGBAImageOriented does not read {case.id}: "
                                    f"{result.stderr.strip()}")
            w, h, _, _, _, rgba = read_pam(out)
            rw, rh, depth, maxval, tuple_type, body = read_pam(references[case.id])
            if (w, h) != (rw, rh):
                raise GenerateError(f"D16 cross-check: {case.id} is {w}x{h} to the reader, {rw}x{rh} referenced")
            worst = 0
            for i in range(w * h):
                values = struct.unpack_from(">4H", body, i * 8)
                if tuple_type == "CMYK":
                    c, m, y, k = (v // 257 for v in values)
                    ink = 255 - k
                    expected = (ink * (255 - c) // 255, ink * (255 - m) // 255, ink * (255 - y) // 255)
                else:
                    expected = tuple(v / 257 for v in values[:3])
                got = rgba[i * 4:i * 4 + 3]
                worst = max(worst, *(abs(a - b) for a, b in zip(got, expected)))
            if worst > allowed:
                raise GenerateError(f"D16 cross-check: {case.id} differs from TIFFReadRGBAImageOriented by {worst:g} "
                                    f"of 255 (class {name} allows {allowed})")
        print(f"D16 cross-check: class {name}: {len(members)} cases ({', '.join(c.id for c in members)})")


# --------------------------------------------------------------- public files


def tiff_pixels(path):
    with open(path, "rb") as f:
        data = f.read()
    try:
        tiff = Tiff(data)
        total = 0
        for index in range(len(tiff.directories())):
            entries = tiff.entries(index)
            if 256 in entries and 257 in entries:
                total += tiff.values(index, 256)[0] * tiff.values(index, 257)[0]
        return total
    except (struct.error, KeyError, ValueError):
        return 0


def public_files(libtiff, pics, work):
    """[(case id, path, extension, licence group, set)] of the archives' TIFF files."""
    out = []
    for archive, prefix in ((libtiff, "libtiff"), (pics, "pics")):
        target = os.path.join(work, prefix)
        os.makedirs(target, exist_ok=True)
        with tarfile.open(archive) as tar:
            for member in tar.getmembers():
                name = member.name
                if not member.isfile() or not name.lower().endswith((".tif", ".tiff")):
                    continue
                parts = name.split("/")
                if prefix == "libtiff" and "/test/images/" not in name:
                    continue
                if prefix == "pics" and "CVS" in parts:
                    continue
                depth = prefix == "pics" and "depth" in parts
                base = os.path.splitext(parts[-1])[0]
                case_id = f"{'depth' if depth else prefix}-{base}".replace(".", "-").replace("_", "-").lower()
                path = os.path.join(target, case_id + os.path.splitext(name)[1].lower())
                with tar.extractfile(member) as src, open(path, "wb") as dst:
                    shutil.copyfileobj(src, dst)
                if depth:
                    chosen = "commit"
                elif prefix == "libtiff":
                    chosen = "commit" if tiff_pixels(path) <= PUBLIC_PIXELS else "full"
                else:
                    chosen = "full"
                group = "public-depth" if depth else f"public-{prefix}"
                out.append((case_id, path, os.path.splitext(name)[1].lower(), group, chosen))
    return sorted(out)


# Public files that hold what no matrix case can: libtiff writes no old-style LZW, so its compat file is the only one.
PUBLIC_GROUPS = {"libtiff-quad-lzw-compat": ["compression-lzw-old"]}


# ---------------------------------------------------------------------- main


def main(argv):
    parser = argparse.ArgumentParser(prog="tiff_generate.py")
    parser.add_argument("--set", choices=("commit", "full"), required=True)
    parser.add_argument("--tool", required=True)
    parser.add_argument("--libtiff", required=True)
    parser.add_argument("--pics", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--rows", required=True)
    parser.add_argument("--marks")
    args = parser.parse_args(argv)

    marks = {}
    if args.marks:
        with open(args.marks, encoding="utf-8") as f:
            marks = json.load(f)
    for sub in ("cases", "references"):
        os.makedirs(os.path.join(args.out, sub), exist_ok=True)
    work = tempfile.mkdtemp(prefix="tiff-generate-")
    try:
        rows = []
        if args.set == "commit":
            cases = matrix()
            ids = [c.id for c in cases]
            if len(ids) != len(set(ids)):
                raise GenerateError("two matrix cases share an id")
            inputs, references = {}, {}
            decoded = []
            for case in cases:
                path = write_case(args.tool, case, work)
                result = decode(args.tool, path, os.path.join(work, case.id))
                check_matrix_case(case, result)
                inputs[case.id] = path
                if result["outcome"] == "decode":
                    references[case.id] = result["pages"][0]["file"]
                decoded.append((case, path, result))
            rgba_check(args.tool, cases, inputs, references, work)
            for case, path, result in decoded:
                rows.append(rows_for(case.id, path, result, args.out, ".tif", case.groups,
                                     case.warnings if case.outcome == "decode" else None))
        for case_id, path, extension, group, chosen in public_files(args.libtiff, args.pics, work):
            if chosen != args.set:
                continue
            result = decode(args.tool, path, os.path.join(work, case_id))
            rows.append(rows_for(case_id, path, result, args.out, extension, [group, *PUBLIC_GROUPS.get(case_id, [])]))
        rows.sort(key=lambda r: r["id"])
        for row in rows:
            if row["outcome"] != "decode":
                continue
            mark = marks[row["id"]] if row["id"] in marks else REGISTER
            if mark:
                row["pending"] = mark
        with open(args.rows, "w", encoding="utf-8", newline="\n") as f:
            json.dump(rows, f, indent=2)
            f.write("\n")
        print(f"{args.set}: {len(rows)} cases, {sum(r['outcome'] == 'decode' for r in rows)} decoded")
        return 0
    except GenerateError as error:
        print(f"::error::tiff_generate: {error}", file=sys.stderr)
        return 1
    finally:
        shutil.rmtree(work, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
