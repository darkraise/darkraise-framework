#!/usr/bin/env python3
"""Writes the JPEG XL decode corpora (the JPEG XL plan's D15) or fetches the nightly one.

jxl_generate.py --corpus jpeg-xl --out DIR
jxl_generate.py --corpus jpeg-xl-full --out DIR
jxl_generate.py --materialize jpeg-xl-full DIR [--root ROOT]
jxl_generate.py --inputs

jpeg-xl (gate commit, LFS): small files cjxl 0.11.2 encodes from images this script draws (synth-*) and the
conformance/jpeg JPEGs recompressed with --lossless_jpeg=1 (jbrd-*), each kept under cases/<id>/ with djxl 0.11.2's
float reference (reference_image.npy), its profile (reference.icc) and, for jbrd-*, the source JPEG as
reconstructed.jpg. Both tools are metadata_tools.json's libjxl pin, run as released, never built.
jpeg-xl-full (gate nightly, storage generated): the 27 level-10 cases of the libjxl conformance suite at SUITE_COMMIT;
only source.json and cases.json are committed, and --materialize fetches each case's files unchanged by the URL and
SHA-256 its row carries.

Each row carries its area (the last decoder phase whose code it needs), the features D15 asks the corpus to cover,
the suite's limits (per frame rms_error and peak_error) and its metadata keys. Synthetic limits are 0 for lossless
cases and otherwise the tightest limit the suite states for the same mode (D16).
"""

import argparse
import json
import os
import shutil
import struct
import subprocess
import sys
import tempfile
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, HERE)

import generate  # noqa: E402

DEFAULT_ROOT = os.path.join(ROOT, "tests", "assets", "verification", "conformance")
CORPORA = ("jpeg-xl", "jpeg-xl-full")
COMMIT_BYTE_CAP = 25 * 1024 * 1024
TOOL_TIMEOUT_SECONDS = 600
AREAS = ("modular-core", "modular", "vardct", "filters", "colour", "features", "animation", "jbrd")

SUITE_REPOSITORY = "https://github.com/libjxl/conformance"
SUITE_COMMIT = "b1d0f990b03e57bf6d137c365cd5dc8b470b9191"
SUITE_LIST = "testcases/main_level10.txt"
SUITE_RAW = "https://raw.githubusercontent.com/libjxl/conformance/{commit}/{path}"
SUITE_OBJECT = "https://storage.googleapis.com/storage/v1/b/jxl-conformance/o/objects%2F{sha256}?alt=media"
SUITE_LICENCE = "BSD-3-Clause"

# Each suite case's area, its features, its coding mode as the suite's README table states it (None where the table
# names no mode) and the licence of its image beyond the suite's own BSD-3-Clause (the case's source file).
# grayscale is VarDCT by the README, so its area is filters, not the modular-core the plan's phase 4 text names.
SUITE_CASES = {
    "alpha_nonpremultiplied": ("animation", ["alpha"], "modular", None),
    "alpha_premultiplied": ("animation", ["alpha", "alpha-premultiplied"], "vardct", None),
    "alpha_triangles": ("animation", ["alpha"], "modular", "CC0 (source: Jon Sneyers)"),
    "animation_icos4d": ("animation", ["animation", "alpha"], "vardct", "CC0 (source: Jason Hise)"),
    "animation_newtons_cradle": ("animation", ["animation", "palette"], "modular",
                                 "CC BY-SA 3.0 (source: Dominique Toussaint)"),
    "animation_spline": ("animation", ["animation", "splines"], None, None),
    "bench_oriented_brg": ("jbrd", ["jbrd", "orientation", "icc"], "jpeg", None),
    "bicycles": ("filters", ["squeeze", "xyb-modular"], "modular", None),
    "bike": ("filters", ["vardct"], "vardct", "ITU-T T.24 test image (source: itu-t.24_ReadMe.txt)"),
    "blendmodes": ("animation", ["layers", "blend-modes"], "modular", None),
    "cafe": ("jbrd", ["jbrd", "chroma-upsampling"], "jpeg", "ITU-T T.24 test image (source: itu-t.24_ReadMe.txt)"),
    "cmyk_layers": ("animation", ["black", "layers", "icc"], "modular", None),
    "delta_palette": ("modular", ["delta-palette"], "modular", None),
    "grayscale": ("filters", ["grayscale", "icc"], "vardct", None),
    "grayscale_jpeg": ("jbrd", ["jbrd", "grayscale"], "jpeg", None),
    "grayscale_public_university": ("animation", ["squeeze", "grayscale"], "modular",
                                    "CC BY 3.0 (source: Arnold and Richter Cine Technik GmbH)"),
    "lossless_pfm": ("modular", ["float32"], "modular", None),
    "lz77_flower": ("modular", ["lz77"], "modular", None),
    "mul_no_extra_channels": ("animation", ["blend-modes"], "modular", None),
    "noise": ("features", ["noise"], None, None),
    "opsin_inverse": ("filters", ["opsin-inverse"], None, None),
    "patches": ("features", ["patches"], "vardct", None),
    "patches_lossless": ("features", ["patches"], "modular", None),
    "progressive": ("filters", ["lf-frame", "passes", "toc-permutation"], "vardct",
                    "Microsoft Reference Photo Library: use for any purpose with Microsoft's copyright notice "
                    "(source file)"),
    "spot": ("animation", ["spot", "layers"], "modular", None),
    "sunset_logo": ("animation", ["layers", "orientation", "rct"], "modular", "CC0 (source: Jon Sneyers)"),
    "upsampling": ("features", ["upsampling", "alpha"], "vardct", None),
}
# The cases the reconstructed JPEG's pixels decode through: cafe and bench_oriented_brg are YCbCr, grayscale_jpeg is
# one channel (the plan's phases 7 and 8).
SUITE_PIXEL_AREAS = {"bench_oriented_brg": "colour", "cafe": "colour", "grayscale_jpeg": "filters"}
SUITE_EXCLUDED = [{
    "set": "the 18 level-5 cases (testcases/main_level5.txt: the same images encoded at codestream level 5, "
           "named <case>_5, and alpha_triangles, delta_palette and the other level-10 cases listed again)",
    "reason": "the plan's D15 takes the suite's 27 cases (main_level10.txt); the level-5 encodings repeat their "
              "images and decoder paths at 400 MB more fetched per nightly"}]
# The suite case files a row materializes: the input, its descriptor and the references conformance.py reads.
SUITE_FILES = ("input.jxl", "test.json", "reference_image.npy", "reference.icc")

METADATA_KEYS = ("intensity_target", "min_nits", "relative_to_max_display", "linear_below", "extra_channel_type",
                 "bits_per_sample", "exp_bits_per_sample")


class CorpusError(Exception):
    pass


# -- Small writers ------------------------------------------------------------------------------------------------

def sha256_bytes(data):
    import hashlib
    return hashlib.sha256(data).hexdigest()


def write(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(data)


def lcg(seed):
    state = seed & 0xFFFFFFFF
    while True:
        state = (state * 1664525 + 1013904223) & 0xFFFFFFFF
        yield state >> 16


def picture(width, height, channels, maxval, seed, colours=None):
    """Integer samples (rows of channel tuples) of a test picture: gradients, a disc, bars and a little noise, all in
    integer arithmetic so the picture is the same on every host. colours, when given, limits it to that many
    distinct pixels."""
    noise = lcg(seed)
    rows = []
    cx, cy, r2 = width * 2 // 3, height // 2, (min(width, height) // 3) ** 2
    for y in range(height):
        row = []
        for x in range(width):
            inside = (x - cx) ** 2 + (y - cy) ** 2 < r2
            bar = (x // 8) % 2
            pixel = []
            for c in range(channels):
                if c == 0:
                    v = x * maxval // max(1, width - 1)
                elif c == 1:
                    v = y * maxval // max(1, height - 1)
                elif c == 2:
                    v = (x + y) * maxval // max(1, width + height - 2)
                else:
                    v = ((x * 7 + y * 3) % 64) * maxval // 63
                if inside:
                    v = maxval - v
                if bar and c == 1:
                    v = v * 3 // 4
                v += (next(noise) % 9 - 4) * max(1, maxval // 255)
                pixel.append(min(maxval, max(0, v)))
            if colours:
                pixel = [((p * colours) // (maxval + 1)) * maxval // max(1, colours - 1) for p in pixel]
            row.append(tuple(pixel))
        rows.append(row)
    return rows


def pnm(rows, maxval):
    height, width, channels = len(rows), len(rows[0]), len(rows[0][0])
    kind = {1: b"P5", 3: b"P6"}[channels]
    fmt = ">H" if maxval > 255 else "B"
    body = b"".join(struct.pack(fmt, v) for row in rows for pixel in row for v in pixel)
    return kind + b"\n%d %d\n%d\n" % (width, height, maxval) + body


def pam(rows, maxval, tupltypes):
    height, width, channels = len(rows), len(rows[0]), len(rows[0][0])
    fmt = ">H" if maxval > 255 else "B"
    head = b"P7\nWIDTH %d\nHEIGHT %d\nDEPTH %d\nMAXVAL %d\n" % (width, height, channels, maxval)
    head += b"".join(b"TUPLTYPE " + t.encode() + b"\n" for t in tupltypes) + b"ENDHDR\n"
    return head + b"".join(struct.pack(fmt, v) for row in rows for pixel in row for v in pixel)


def pfm(rows):
    """A little-endian colour PFM, bottom row first, of float samples."""
    height, width = len(rows), len(rows[0])
    body = b"".join(struct.pack("<3f", *pixel) for row in reversed(rows) for pixel in row)
    return b"PF\n%d %d\n-1.0\n" % (width, height) + body


def png_chunk(kind, data):
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)


def png_image_data(rows, bit_depth):
    fmt = ">H" if bit_depth == 16 else "B"
    raw = b"".join(b"\0" + b"".join(struct.pack(fmt, v) for pixel in row for v in pixel) for row in rows)
    return zlib.compress(raw, 9)


def png(rows, bit_depth=8, extra=()):
    height, width, channels = len(rows), len(rows[0]), len(rows[0][0])
    colour_type = {1: 0, 2: 4, 3: 2, 4: 6}[channels]
    out = b"\x89PNG\r\n\x1a\n" + png_chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, bit_depth, colour_type,
                                                                 0, 0, 0))
    for kind, data in extra:
        out += png_chunk(kind, data)
    return out + png_chunk(b"IDAT", png_image_data(rows, bit_depth)) + png_chunk(b"IEND", b"")


def apng_crop(first, crops):
    """An RGBA APNG whose full first frame is disposed to the background, so libjxl saves no reference from it, and
    whose (x, y, rows) frames replace a sub-rectangle each: every crop frame lies over a reference slot nothing has
    saved, the canvas under it never drawn (apng.cc in libjxl 0.11.2 keeps a sub-rectangle as a crop frame)."""
    height, width = len(first), len(first[0])
    out = b"\x89PNG\r\n\x1a\n" + png_chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0))
    out += png_chunk(b"acTL", struct.pack(">II", 1 + len(crops), 0))
    out += png_chunk(b"fcTL", struct.pack(">IIIIIHHBB", 0, width, height, 0, 0, 1, 10, 1, 0))
    out += png_chunk(b"IDAT", png_image_data(first, 8))
    sequence = 1
    for x, y, rows in crops:
        out += png_chunk(b"fcTL", struct.pack(">IIIIIHHBB", sequence, len(rows[0]), len(rows), x, y, 1, 10, 1, 0))
        sequence += 1
        out += png_chunk(b"fdAT", struct.pack(">I", sequence) + png_image_data(rows, 8))
        sequence += 1
    return out + png_chunk(b"IEND", b"")


def exif_orientation(orientation):
    """A little-endian TIFF EXIF block holding one IFD0 entry: Orientation."""
    return b"II*\0" + struct.pack("<I", 8) + struct.pack("<H", 1) + struct.pack("<HHII", 0x0112, 3, 1, orientation) + \
        struct.pack("<I", 0)


XMP = (b'<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">'
       b'<rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:title><rdf:Alt>'
       b'<rdf:li xml:lang="x-default">darkraise jpeg-xl corpus</rdf:li></rdf:Alt></dc:title></rdf:Description>'
       b'</rdf:RDF></x:xmpmeta>')


# -- The codestream header: float16 by rewriting a 16-bit integer image's bit depth --------------------------------

class Bits:
    """LSB-first bits (ISO/IEC 18181-1 B.2)."""

    def __init__(self, data):
        self.data, self.pos = data, 0

    def read(self, n):
        value = 0
        for i in range(n):
            byte = self.data[(self.pos + i) >> 3]
            value |= ((byte >> ((self.pos + i) & 7)) & 1) << i
        self.pos += n
        return value

    def u32(self, *distributions):
        selector = self.read(2)
        kind, a, b = distributions[selector]
        return a if kind == "val" else self.read(a) + b

    def u64(self):
        selector = self.read(2)
        if selector == 0:
            return 0
        if selector == 1:
            return 1 + self.read(4)
        if selector == 2:
            return 17 + self.read(8)
        raise CorpusError("a U64 above 272 in a header this script rewrites")


def bit_slice(data, start, end):
    bits = Bits(data)
    bits.pos = start
    return [bits.read(1) for _ in range(end - start)]


def pack_bits(bits):
    out = bytearray((len(bits) + 7) // 8)
    for i, bit in enumerate(bits):
        out[i >> 3] |= bit << (i & 7)
    return bytes(out)


def as_float16(codestream):
    """The codestream of a lossless 16-bit integer image with its BitDepth rewritten to float, 16 bits with 5 exponent
    bits, so its stored samples (each a half-float's bit pattern) read as half floats. Only the header this script's
    encodes produce is accepted: no extra fields, no extra channels, the default colour encoding, no extensions and
    the default transform data, so the first frame starts at the byte after the header."""
    bits = Bits(codestream)
    if bits.read(16) != 0x0AFF:
        raise CorpusError("not a bare JPEG XL codestream")
    # SizeHeader (A.3.1)
    if bits.read(1):
        bits.read(5)
        ratio = bits.read(3)
        if ratio == 0:
            bits.read(5)
    else:
        bits.u32(("bits", 9, 1), ("bits", 13, 1), ("bits", 18, 1), ("bits", 30, 1))
        if bits.read(3) == 0:
            bits.u32(("bits", 9, 1), ("bits", 13, 1), ("bits", 18, 1), ("bits", 30, 1))
    # ImageMetadata (A.6)
    if bits.read(1):
        raise CorpusError("all-default ImageMetadata: 8-bit, not the 16-bit image as_float16 rewrites")
    if bits.read(1):
        raise CorpusError("extra_fields set in a header as_float16 rewrites")
    depth_start = bits.pos
    if bits.read(1):
        raise CorpusError("already a float image")
    depth = bits.u32(("val", 8, 0), ("val", 10, 0), ("val", 12, 0), ("bits", 6, 1))
    depth_end = bits.pos
    if depth != 16:
        raise CorpusError(f"a {depth}-bit image, not 16")
    if bits.read(1):
        raise CorpusError("modular_16bit_buffers set: half-float patterns need 32-bit buffers")
    if bits.u32(("val", 0, 0), ("val", 1, 0), ("bits", 4, 2), ("bits", 12, 1)) != 0:
        raise CorpusError("extra channels in a header as_float16 rewrites")
    if bits.read(1):
        raise CorpusError("xyb_encoded in a lossless image")
    if not bits.read(1):
        raise CorpusError("a colour encoding other than the default in a header as_float16 rewrites")
    if bits.u64() != 0:
        raise CorpusError("header extensions in a header as_float16 rewrites")
    if not bits.read(1):
        raise CorpusError("custom transform data in a header as_float16 rewrites")
    header_end = bits.pos
    frame_start = (header_end + 7) // 8
    # Float, U32 selector 1 (Val(16)), exponent bits 5 stored as 4 bits of 5 - 1.
    depth_bits = [1, 1, 0] + [(4 >> i) & 1 for i in range(4)]
    head = bit_slice(codestream, 0, depth_start) + depth_bits + bit_slice(codestream, depth_end, header_end)
    return pack_bits(head) + codestream[frame_start:]


def plain_header(codestream):
    """(extra_fields bit, end of the colour encoding, end of the header) of a lossless integer RGB image's codestream
    header with no extra fields, no extra channels, the default colour encoding, no extensions and the default
    transform data, as cjxl -d 0 writes it for an 8-bit PPM."""
    bits = Bits(codestream)
    if bits.read(16) != 0x0AFF:
        raise CorpusError("not a bare JPEG XL codestream")
    if bits.read(1):
        bits.read(5)
        if bits.read(3) == 0:
            bits.read(5)
    else:
        bits.u32(("bits", 9, 1), ("bits", 13, 1), ("bits", 18, 1), ("bits", 30, 1))
        if bits.read(3) == 0:
            bits.u32(("bits", 9, 1), ("bits", 13, 1), ("bits", 18, 1), ("bits", 30, 1))
    if bits.read(1):
        raise CorpusError("all-default ImageMetadata in a header this script rewrites")
    extra_fields = bits.pos
    if bits.read(1):
        raise CorpusError("extra_fields set in a header this script rewrites")
    if bits.read(1):
        raise CorpusError("a float image in a header this script rewrites")
    bits.u32(("val", 8, 0), ("val", 10, 0), ("val", 12, 0), ("bits", 6, 1))
    bits.read(1)
    if bits.u32(("val", 0, 0), ("val", 1, 0), ("bits", 4, 2), ("bits", 12, 1)) != 0:
        raise CorpusError("extra channels in a header this script rewrites")
    if bits.read(1):
        raise CorpusError("xyb_encoded in a lossless image")
    if not bits.read(1):
        raise CorpusError("a colour encoding other than the default in a header this script rewrites")
    colour_end = bits.pos
    if bits.u64() != 0:
        raise CorpusError("header extensions in a header this script rewrites")
    if not bits.read(1):
        raise CorpusError("custom transform data in a header this script rewrites")
    return extra_fields, colour_end, bits.pos


def u32_bits(selector, value, width):
    return [(selector >> i) & 1 for i in range(2)] + [(value >> i) & 1 for i in range(width)]


def with_preview(codestream, preview):
    """codestream with preview's one frame as its preview frame (ISO/IEC 18181-1 A.6, C.1): extra_fields set with
    orientation 1, no intrinsic size, have_preview and a PreviewHeader of preview's size, no animation, and the default
    tone mapping after the colour encoding. Both are plain_header codestreams of the same kind of image, so preview's
    frame header reads the same under the new header, its default size now the preview's."""
    extra_fields, colour_end, header_end = plain_header(codestream)
    _, _, preview_end = plain_header(preview)
    sizes = Bits(preview)
    sizes.pos = 16
    if sizes.read(1):
        raise CorpusError("a preview image whose SizeHeader is small: write its size out")
    height = sizes.u32(("bits", 9, 1), ("bits", 13, 1), ("bits", 18, 1), ("bits", 30, 1))
    if sizes.read(3) != 0:
        raise CorpusError("a preview image whose width is given by a ratio")
    width = sizes.u32(("bits", 9, 1), ("bits", 13, 1), ("bits", 18, 1), ("bits", 30, 1))
    if not (1 <= width <= 64 and 1 <= height <= 64):
        raise CorpusError(f"a {width}x{height} preview; this script writes sizes up to 64")
    # PreviewHeader: div8 off, ysize as BitsOffset(6, 1), ratio 0, xsize as BitsOffset(6, 1).
    preview_header = [0] + u32_bits(0, height - 1, 6) + [0, 0, 0] + u32_bits(0, width - 1, 6)
    extra = [1, 0, 0, 0, 0, 1] + preview_header + [0]
    head = (bit_slice(codestream, 0, extra_fields) + extra + bit_slice(codestream, extra_fields + 1, colour_end) + [1]
            + bit_slice(codestream, colour_end, header_end))
    return pack_bits(head) + preview[(preview_end + 7) // 8:] + codestream[(header_end + 7) // 8:]


def with_loops(codestream, loops):
    """codestream with its AnimationHeader's num_loops (0) rewritten to loops, 1 to 7 as Bits(3) (ISO/IEC 18181-1
    A.6, A.7): libjxl 0.11.2's APNG and GIF readers set no loop count, so cjxl writes 0 for every input. Only the
    header cjxl -d 0 writes for an 8-bit RGBA APNG is accepted: orientation 1, no intrinsic size, no preview, an
    animation without timecodes, 8-bit integer samples, one all-default alpha channel, the default colour encoding and
    tone mapping, no extensions and the default transform data, so the first frame starts at the byte after it."""
    if not 1 <= loops <= 7:
        raise CorpusError(f"{loops} loops: this script writes 1 to 7")
    bits = Bits(codestream)
    if bits.read(16) != 0x0AFF:
        raise CorpusError("not a bare JPEG XL codestream")
    if bits.read(1):
        bits.read(5)
        if bits.read(3) == 0:
            bits.read(5)
    else:
        bits.u32(("bits", 9, 1), ("bits", 13, 1), ("bits", 18, 1), ("bits", 30, 1))
        if bits.read(3) == 0:
            bits.u32(("bits", 9, 1), ("bits", 13, 1), ("bits", 18, 1), ("bits", 30, 1))
    if bits.read(1) or not bits.read(1):
        raise CorpusError("ImageMetadata without extra fields: not an animation")
    if bits.read(3) or bits.read(1) or bits.read(1):
        raise CorpusError("an orientation, intrinsic size or preview in a header with_loops rewrites")
    if not bits.read(1):
        raise CorpusError("no animation in a header with_loops rewrites")
    bits.u32(("val", 100, 0), ("val", 1000, 0), ("bits", 10, 1), ("bits", 30, 1))
    bits.u32(("val", 1, 0), ("val", 1001, 0), ("bits", 8, 1), ("bits", 10, 1))
    loops_start = bits.pos
    if bits.u32(("val", 0, 0), ("bits", 3, 0), ("bits", 16, 0), ("bits", 32, 0)) != 0:
        raise CorpusError("an animation that already loops a set number of times")
    loops_end = bits.pos
    if bits.read(1):
        raise CorpusError("timecodes in a header with_loops rewrites")
    if bits.read(1) or bits.u32(("val", 8, 0), ("val", 10, 0), ("val", 12, 0), ("bits", 6, 1)) != 8:
        raise CorpusError("samples other than 8-bit integers in a header with_loops rewrites")
    bits.read(1)
    if bits.u32(("val", 0, 0), ("val", 1, 0), ("bits", 4, 2), ("bits", 12, 1)) != 1 or not bits.read(1):
        raise CorpusError("extra channels other than one all-default alpha in a header with_loops rewrites")
    if bits.read(1):
        raise CorpusError("xyb_encoded in a lossless image")
    if not bits.read(1) or not bits.read(1):
        raise CorpusError("a colour encoding or tone mapping other than the default in a header with_loops rewrites")
    if bits.u64() != 0:
        raise CorpusError("header extensions in a header with_loops rewrites")
    if not bits.read(1):
        raise CorpusError("custom transform data in a header with_loops rewrites")
    header_end = bits.pos
    head = (bit_slice(codestream, 0, loops_start) + u32_bits(1, loops, 3)
            + bit_slice(codestream, loops_end, header_end))
    return pack_bits(head) + codestream[(header_end + 7) // 8:]


def plain_frame(codestream, what):
    """(do_YCbCr bit, custom_size_or_origin bit, end of the TOC's permutation bit, first byte of the TOC's entries) of a
    plain_header codestream's one modular frame (ISO/IEC 18181-1 C.2, libjxl's FrameHeader). Only a single-pass frame
    with no extra channels, no custom size, replace blending, no name, no restoration filters and no extensions is
    accepted, so the frame header and the TOC's permutation bit end before the TOC's entries, which start on a byte and
    are copied unchanged."""
    _, _, header_end = plain_header(codestream)
    bits = Bits(codestream)
    bits.pos = ((header_end + 7) // 8) * 8

    def expect(value, field):
        if value:
            raise CorpusError(f"{field} in a frame header {what} rewrites")

    expect(bits.read(1), "all_default")
    expect(bits.read(2), "a frame type other than regular")
    if not bits.read(1):
        raise CorpusError(f"a VarDCT frame in a frame header {what} rewrites")
    expect(bits.u64(), "flags")
    alternate = bits.pos
    expect(bits.read(1), "do_YCbCr")
    expect(bits.read(2), "upsampling")
    bits.read(2)  # group_size_shift
    expect(bits.read(2), "more than one pass")
    custom = bits.pos
    expect(bits.read(1), "custom_size_or_origin")
    expect(bits.read(2), "a blend mode other than replace")
    if not bits.read(1):
        raise CorpusError(f"a frame that is not the last in a frame header {what} rewrites")
    expect(bits.read(2), "a name")
    expect(bits.read(1), "all-default restoration filters")
    expect(bits.read(1), "Gaborish")
    expect(bits.read(2), "EPF")
    expect(bits.u64(), "restoration filter extensions")
    expect(bits.u64(), "frame header extensions")
    expect(bits.read(1), "a permuted TOC")
    return alternate, custom, bits.pos, (bits.pos + 7) // 8


def as_modular_ycbcr(codestream, modes):
    """A plain_frame codestream whose frame is rewritten to YCbCr: do_YCbCr set and a chroma subsampling of the three
    channel modes (0 is half size where another channel is full; 1, 2 and 3 are full size in both, in width, in
    height). Its stored samples then read as Cb, Y and Cr."""
    alternate, _, end, toc_start = plain_frame(codestream, "as_modular_ycbcr")
    subsampling = [mode >> i & 1 for mode in modes for i in range(2)]
    head = bit_slice(codestream, 0, alternate) + [1] + subsampling + bit_slice(codestream, alternate + 1, end)
    return pack_bits(head) + codestream[toc_start:]


def with_canvas(codestream, width, height):
    """A plain_frame codestream whose image is rewritten to width x height (at most 512 each), smaller than its frame,
    which keeps its size as a crop at (0, 0) (custom_size_or_origin, x0 and y0 0, its old size, each up to 255): a
    frame over the whole canvas and past it, so not a partial frame and with no blending source."""
    extra_fields, _, _ = plain_header(codestream)
    sizes = Bits(codestream)
    sizes.pos = 16
    if sizes.read(1):
        raise CorpusError("an image whose SizeHeader is small: write its size out")
    old_height = sizes.u32(("bits", 9, 1), ("bits", 13, 1), ("bits", 18, 1), ("bits", 30, 1))
    if sizes.read(3) != 0:
        raise CorpusError("an image whose width is given by a ratio")
    old_width = sizes.u32(("bits", 9, 1), ("bits", 13, 1), ("bits", 18, 1), ("bits", 30, 1))
    if sizes.pos != extra_fields - 1 or not (width < old_width <= 255 and height < old_height <= 255):
        raise CorpusError(f"a {old_width}x{old_height} image cannot hold a crop past a {width}x{height} canvas")
    _, custom, end, toc_start = plain_frame(codestream, "with_canvas")
    size = [0] + u32_bits(0, height - 1, 9) + [0, 0, 0] + u32_bits(0, width - 1, 9)
    crop = [1] + u32_bits(0, 0, 8) + u32_bits(0, 0, 8) + u32_bits(0, old_width, 8) + u32_bits(0, old_height, 8)
    head = (bit_slice(codestream, 0, 16) + size + bit_slice(codestream, sizes.pos, custom) + crop
            + bit_slice(codestream, custom + 1, end))
    return pack_bits(head) + codestream[toc_start:]


def float16_patterns(rows):
    return [[tuple(struct.unpack("<H", struct.pack("<e", v))[0] for v in pixel) for pixel in row] for row in rows]


# -- Containers ---------------------------------------------------------------------------------------------------

def boxes(data):
    pos, out = 0, []
    while pos < len(data):
        size, kind = struct.unpack(">I4s", data[pos:pos + 8])
        head = 8
        if size == 1:
            size, head = struct.unpack(">Q", data[pos + 8:pos + 16])[0], 16
        elif size == 0:
            size = len(data) - pos
        out.append((kind, data[pos + head:pos + size]))
        pos += size
    return out


def box(kind, payload):
    return struct.pack(">I4s", 8 + len(payload), kind) + payload


def split_jxlp(container, parts):
    """The container with its jxlc box replaced by parts jxlp boxes holding the codestream in order."""
    out = b""
    for kind, payload in boxes(container):
        if kind != b"jxlc":
            out += box(kind, payload)
            continue
        cut = [len(payload) * i // parts for i in range(parts + 1)]
        for i in range(parts):
            index = i | (0x80000000 if i == parts - 1 else 0)
            out += box(b"jxlp", struct.pack(">I", index) + payload[cut[i]:cut[i + 1]])
    return out


def in_codestream(data, rewrite):
    """A bare codestream rewritten, or a container with its jxlc box's codestream rewritten."""
    if data[:2] == b"\xff\x0a":
        return rewrite(data)
    kinds = [kind for kind, _ in boxes(data)]
    if kinds.count(b"jxlc") != 1:
        raise CorpusError(f"a container without one jxlc box: {kinds}")
    return b"".join(box(kind, rewrite(payload) if kind == b"jxlc" else payload) for kind, payload in boxes(data))


def box_kinds(data):
    if data[:2] == b"\xff\x0a":
        return ["codestream"]
    return [kind.decode("latin-1") for kind, _ in boxes(data)]


# -- Tools ----------------------------------------------------------------------------------------------------------

class Tools:
    def __init__(self):
        self.commands = generate.metadata_tools("libjxl")

    def run(self, name, *arguments):
        result = subprocess.run([*self.commands[name], *arguments], capture_output=True, timeout=TOOL_TIMEOUT_SECONDS)
        if result.returncode != 0:
            raise CorpusError(f"{name} {' '.join(arguments)} exited {result.returncode}: "
                              f"{result.stderr.decode(errors='replace').strip()[-400:]}")
        return result.stdout.decode(errors="replace")


def jxlinfo_depths(text):
    """(bits_per_sample, exp_bits_per_sample) lists: the colour channels' then each extra channel's, as jxlinfo -v
    prints them."""
    bits, exps = [], []
    first = next(line for line in text.splitlines() if line.startswith(("JPEG XL image", "JPEG XL animation")))
    part = first.split(",")[3].strip()
    bits.append(int(part.split("-bit")[0]))
    exps.append(int(part.split("(")[1].split(" ")[0]) if "float" in part else 0)
    for line in text.splitlines():
        line = line.strip()
        if line.startswith("bits_per_sample:"):
            bits.append(int(line.split(":")[1]))
            exps.append(0)
        elif line.startswith("exponent_bits_per_sample:") and len(exps) > 1:
            exps[-1] = int(line.split(":")[1])
    return bits, exps


def npy_shape(data):
    if data[:6] != b"\x93NUMPY":
        raise CorpusError("not a .npy file")
    length = struct.unpack("<H", data[8:10])[0]
    header = data[10:10 + length].decode("latin-1")
    if "'descr': '<f4'" not in header or "'fortran_order': False" not in header:
        raise CorpusError(f"a .npy header this corpus does not use: {header.strip()}")
    shape = header.split("'shape': (")[1].split(")")[0]
    return [int(v) for v in shape.split(",") if v.strip()]


def npy_floats(data):
    length = struct.unpack("<H", data[8:10])[0]
    body = data[10 + length:]
    return struct.unpack(f"<{len(body) // 4}f", body)


# -- The synthetic and recompressed cases ---------------------------------------------------------------------------

LOSSLESS_PLAIN = ["-d", "0", "-C", "0", "--modular_palette_colors=0", "-X", "0",
                  "-Y", "0", "--patches=0"]
VARDCT_PLAIN = ["-d", "1", "--gaborish=0", "--epf=0", "--patches=0", "--dots=0", "--noise=0"]
ENCODINGS = [
    # (name, -x color_space, bits of the lossless form, intensity target or None)
    ("srgb", "RGB_D65_SRG_Rel_SRG", 8, None),
    ("display-p3", "RGB_D65_DCI_Rel_SRG", 8, None),
    ("rec2020", "RGB_D65_202_Rel_709", 10, None),
    ("custom", "RGB_0.32;0.33_0.7;0.3;0.2;0.75;0.14;0.05_Per_SRG", 8, None),
    ("linear", "RGB_D65_SRG_Rel_Lin", 16, None),
    ("gamma", "RGB_D65_SRG_Rel_g0.45455", 8, None),
    ("dci", "RGB_DCI_DCI_Rel_DCI", 12, None),
    ("709", "RGB_D65_SRG_Rel_709", 8, None),
    ("pq", "RGB_D65_202_Rel_PeQ", 10, None),
    ("hlg", "RGB_D65_202_Rel_HLG", 10, 1000),
]
JBRD = [
    # (id, conformance/jpeg case, features, pixel area)
    ("jbrd-baseline-420", "photo-huff-base-420-q90", ["jbrd-baseline", "jbrd-420"], "colour"),
    ("jbrd-progressive", "synthetic-huff-prog-420-q90", ["jbrd-progressive", "jbrd-420"], "colour"),
    ("jbrd-restarts-1", "photo-huff-base-420-q90-rst1", ["jbrd-restarts"], "colour"),
    ("jbrd-restarts-7", "photo-huff-base-420-q90-rst7", ["jbrd-restarts"], "colour"),
    ("jbrd-444", "synthetic-huff-base-444-q90", ["jbrd-444"], "colour"),
    ("jbrd-422", "synthetic-huff-base-422-q90", ["jbrd-422"], "colour"),
    ("jbrd-grayscale", "grayphoto-huff-base-gray-q90", ["jbrd-grayscale"], "filters"),
    ("jbrd-exif", "photo-huff-base-420-q90-exif", ["jbrd-exif", "jbrd-app"], "colour"),
    ("jbrd-xmp", "photo-huff-base-420-q90-xmp", ["jbrd-app"], "colour"),
    ("jbrd-iptc", "photo-huff-base-420-q90-iptc", ["jbrd-app"], "colour"),
]
JBRD_DERIVED_SOURCE = "photo-huff-base-420-q90"
JBRD_DERIVED_COMMENT = b"darkraise jpeg-xl corpus: a COM segment"
JBRD_DERIVED_TAIL = bytes(range(64))


# conformance/jpeg's ICC case holds a header-only profile libjxl cannot parse, so the ICC case is derived: this
# repository's LittleCMS gamma 1.8 profile in an APP2 segment of the baseline JPEG.
JBRD_ICC = os.path.join(ROOT, "tests", "assets", "verification", "icc", "gamma-1.8.icc")


def with_icc(jpeg, icc=None):
    """The JPEG with an APP2 ICC_PROFILE segment (one chunk) holding icc, or JBRD_ICC, after its APP0."""
    if icc is None:
        with open(JBRD_ICC, "rb") as f:
            icc = f.read()
    app0_end = app0_end_of(jpeg)
    payload = b"ICC_PROFILE\0\x01\x01" + icc
    return jpeg[:app0_end] + b"\xff\xe2" + struct.pack(">H", 2 + len(payload)) + payload + jpeg[app0_end:]


def with_enumerated_header(transcoded, plain):
    """transcoded (cjxl --lossless_jpeg=1 of a JPEG whose ICC profile is the one libjxl makes for sRGB) with its
    codestream header, which holds that profile, replaced by plain's (the same JPEG without the profile), which
    names sRGB: cjxl writes the header and the frame as two jxlp boxes around the jbrd box, and the frame is the
    same in both. The jbrd box keeps its ICC segment, which a decoder fills from the encoding's own profile."""
    ours, theirs = boxes(transcoded), boxes(plain)
    kinds = [kind for kind, _ in ours]
    if kinds != [b"JXL ", b"ftyp", b"jxlp", b"jbrd", b"jxlp"] or [kind for kind, _ in theirs] != kinds:
        raise CorpusError(f"boxes {kinds} and {[kind for kind, _ in theirs]}, not a header jxlp, jbrd and a frame jxlp")
    if ours[4] != theirs[4]:
        raise CorpusError("the two transcodes' frames differ")
    return b"".join(box(kind, theirs[2][1] if i == 2 else payload) for i, (kind, payload) in enumerate(ours))


def app0_end_of(jpeg):
    if jpeg[:4] != b"\xff\xd8\xff\xe0":
        raise CorpusError("a derived jbrd case's source does not open with APP0")
    return 4 + struct.unpack(">H", jpeg[4:6])[0]


def with_comment_and_tail(jpeg):
    """The JPEG with a COM segment after its APP0 and 64 bytes after its EOI."""
    app0_end = app0_end_of(jpeg)
    com = b"\xff\xfe" + struct.pack(">H", 2 + len(JBRD_DERIVED_COMMENT)) + JBRD_DERIVED_COMMENT
    return jpeg[:app0_end] + com + jpeg[app0_end:] + JBRD_DERIVED_TAIL


def synthetic_cases():
    """Each synthetic case: (id, area, features, mode, input file name, input bytes, cjxl options, post-process)."""
    rgb8 = picture(64, 48, 3, 255, 1)
    cases = [
        ("synth-mc-gray8", "modular-core", ["modular-lossless"], "lossless", "in.pgm",
         pnm(picture(64, 48, 1, 255, 2), 255), LOSSLESS_PLAIN, None),
        ("synth-mc-rgb8", "modular-core", ["modular-lossless"], "lossless", "in.ppm", pnm(rgb8, 255), LOSSLESS_PLAIN,
         None),
        ("synth-mc-rgb16", "modular-core", ["modular-lossless"], "lossless", "in.ppm",
         pnm(picture(64, 48, 3, 65535, 3), 65535), LOSSLESS_PLAIN, None),
        ("synth-mc-groups", "modular-core", ["modular-lossless", "groups"], "lossless", "in.ppm",
         pnm(picture(280, 260, 3, 255, 4), 255), LOSSLESS_PLAIN, None),
        ("synth-jxlp", "modular-core", ["jxlp"], "lossless", "in.ppm", pnm(rgb8, 255),
         LOSSLESS_PLAIN + ["--container=1"], "jxlp"),
        ("synth-brob", "modular-core", ["brob"], "lossless", "in.png",
         png(rgb8, extra=[(b"eXIf", exif_orientation(1)), (b"iTXt", b"XML:com.adobe.xmp\0\0\0\0\0" + XMP)]),
         LOSSLESS_PLAIN + ["--compress_boxes=1"], None),
        ("synth-mod-default", "modular", ["modular-lossless", "transforms"], "lossless", "in.ppm", pnm(rgb8, 255),
         ["-d", "0"], None),
        ("synth-mod-palette", "modular", ["palette"], "lossless", "in.ppm",
         pnm(picture(64, 48, 3, 255, 5, colours=4), 255), ["-d", "0"], None),
        ("synth-float32", "modular", ["float32"], "lossless", "in.pfm",
         pfm([[tuple(v / 255.0 * 1.25 - 0.125 for v in pixel) for pixel in row] for row in rgb8]), ["-d", "0"], None),
        ("synth-float16", "modular", ["float16"], "lossless", "in.ppm",
         pnm(float16_patterns([[tuple(v / 255.0 * 1.25 - 0.125 for v in pixel) for pixel in row] for row in rgb8]),
             65535), LOSSLESS_PLAIN, "float16"),
        ("synth-depth-thermal", "modular", ["depth", "thermal"], "lossless", "in.pam",
         pam(picture(64, 48, 5, 255, 6), 255, ["RGB", "Depth", "Thermal"]), ["-d", "0"], None),
    ]
    for orientation in range(1, 9):
        cases.append((f"synth-orientation-{orientation}", "modular-core", [f"orientation-{orientation}"], "lossless",
                      "in.png", png(picture(40, 24, 3, 255, 10 + orientation),
                                    extra=[(b"eXIf", exif_orientation(orientation))]),
                      LOSSLESS_PLAIN + ["--compress_boxes=0"], None))
    for name, space, bits, target in ENCODINGS:
        maxval = (1 << bits) - 1
        rows = picture(64, 48, 3, maxval, 20 + len(cases))
        extra = ["--intensity_target", str(target)] if target else []
        hdr = [f"{name}-{bits}"] if name in ("pq", "hlg") else []
        cases.append((f"synth-enc-{name}-lossless", "colour", [f"enc-{name}-lossless"] + hdr, "lossless", "in.ppm",
                      pnm(rows, maxval), ["-d", "0", "-x", f"color_space={space}"] + extra, None))
        cases.append((f"synth-enc-{name}-xyb", "colour", [f"enc-{name}-xyb"] + hdr, "vardct", "in.ppm",
                      pnm(rows, maxval), ["-d", "1", "-x", f"color_space={space}"] + extra, None))
    for name, space, target in (("pq", "RGB_D65_202_Rel_PeQ", None), ("hlg", "RGB_D65_202_Rel_HLG", 1000)):
        for bits in (12, 16):
            maxval = (1 << bits) - 1
            rows = picture(64, 48, 3, maxval, 40 + bits)
            extra = ["--intensity_target", str(target)] if target else []
            for form, options, mode in (("lossless", ["-d", "0"], "lossless"), ("xyb", ["-d", "1"], "vardct")):
                cases.append((f"synth-{name}-{bits}-{form}", "colour", [f"{name}-{bits}"], mode, "in.ppm",
                              pnm(rows, maxval), options + ["-x", f"color_space={space}"] + extra, None))
    photo = picture(256, 192, 3, 255, 7)
    cases += [
        ("synth-vardct-d1", "vardct", ["vardct-no-filters"], "vardct", "in.ppm", pnm(photo, 255), VARDCT_PLAIN, None),
        ("synth-vardct-d4", "vardct", ["vardct-no-filters"], "vardct", "in.ppm", pnm(photo, 255),
         ["-d", "4"] + VARDCT_PLAIN[2:], None),
        ("synth-vardct-gray", "vardct", ["vardct-no-filters", "grayscale"], "vardct", "in.pgm",
         pnm(picture(256, 192, 1, 255, 8), 255), VARDCT_PLAIN, None),
        ("synth-vardct-gray-plain", "vardct", ["grayscale", "no-colour-transform"], "vardct", "in.pgm",
         pnm(picture(256, 192, 1, 255, 8), 255), ["-d", "1", "--disable_perceptual_optimizations"], None),
        ("synth-vardct-gray-alpha-plain", "vardct", ["grayscale", "alpha", "no-colour-transform"], "vardct",
         "in.pam", pam(picture(256, 192, 2, 255, 12), 255, ["GRAYSCALE_ALPHA"]),
         ["-d", "1", "--disable_perceptual_optimizations"], None),
        ("synth-vardct-groups", "vardct", ["vardct-no-filters", "groups"], "vardct", "in.ppm",
         pnm(picture(300, 280, 3, 255, 9), 255), VARDCT_PLAIN, None),
        ("synth-gaborish", "filters", ["gaborish"], "vardct", "in.ppm", pnm(photo, 255),
         ["-d", "1", "--gaborish=1", "--epf=0", "--patches=0", "--dots=0", "--noise=0"], None),
        ("synth-epf-3", "filters", ["epf"], "vardct", "in.ppm", pnm(photo, 255),
         ["-d", "1", "--gaborish=0", "--epf=3", "--patches=0", "--dots=0", "--noise=0"], None),
        ("synth-lf-frame-1", "filters", ["lf-frame"], "vardct", "in.ppm", pnm(photo, 255),
         ["-d", "1", "--progressive_dc=1"], None),
        ("synth-lf-frame-2", "filters", ["lf-frame"], "vardct", "in.ppm",
         pnm(picture(300, 280, 3, 255, 11), 255), ["-d", "1", "--progressive_dc=2"], None),
        ("synth-lf-frame-alpha", "filters", ["lf-frame", "alpha"], "vardct", "in.pam",
         pam(picture(256, 192, 4, 255, 13), 255, ["RGB_ALPHA"]), ["-d", "1", "--progressive_dc=1"], None),
        # Effort 2's gradient-only trees take libjxl's clamped gradient-property table; samples of 2.5 and 3.0 put
        # the 32-bit sum of two neighbours' float bits past the int range.
        ("synth-float32-e2", "modular", ["float32", "gradient-table"], "lossless", "in.pfm",
         pfm([[tuple((0.0, 0.25, 2.5, 3.0)[v % 4] for v in pixel) for pixel in row]
              for row in picture(64, 64, 3, 255, 14)]), ["-d", "0", "-e", "2"], None),
        ("synth-lf-frame-plain", "filters", ["lf-frame", "no-colour-transform"], "vardct", "in.ppm", pnm(photo, 255),
         ["-d", "1", "--progressive_dc=1", "--disable_perceptual_optimizations"], None),
        # No encoder writes a modular YCbCr frame: a lossless frame's header is rewritten so its samples read as
        # Cb, Y and Cr at 4:4:4 (djxl refuses the same rewrite with subsampled chroma at efforts 1 to 7).
        ("synth-modular-ycbcr", "modular", ["modular-ycbcr"], "lossless", "in.ppm",
         pnm(picture(200, 150, 3, 255, 31), 255), ["-d", "0"], "ycbcr"),
    ]
    for factor in (2, 4, 8):
        cases.append((f"synth-upsampling-{factor}", "features", [f"upsampling-{factor}"], "vardct", "in.ppm",
                      pnm(photo, 255), ["-d", "1", f"--resampling={factor}"], None))
    full = [[(10 + x * 5, 200 - y * 4, 120, 255) for x in range(48)] for y in range(40)]
    first = [[(200, 40 + y * 4, 30, 255)] * 24 for y in range(16)]
    second = [[(20, 90, 160 + x * 3, 180) for x in range(20)] for _ in range(12)]
    cases.append(("synth-crop-empty-canvas", "animation", ["crop-empty-canvas", "animation"], "lossless", "in.png",
                  apng_crop(full, [(8, 6, first), (20, 22, second)]), ["-d", "0"], None))
    cases.append(("synth-preview", "animation", ["preview"], "lossless", "in.ppm", pnm(picture(60, 44, 3, 255, 23), 255),
                  LOSSLESS_PLAIN, "preview"))
    cases.append(("synth-animation-loops", "animation", ["animation", "loops"], "lossless", "in.png",
                  apng_crop(full, [(8, 6, first)]), ["-d", "0"], "loops"))
    cases.append(("synth-preview-large", "features", ["preview", "preview-large"], "lossless", "in.ppm",
                  preview_input(), LOSSLESS_PLAIN, "preview-large"))
    cases.append(("synth-crop-over-canvas", "features", ["crop-over-canvas"], "lossless", "in.ppm",
                  pnm(picture(60, 44, 3, 255, 37), 255), LOSSLESS_PLAIN, "canvas"))
    # 300 copies of one glyph on one line: one reference patch drawn at 300 positions, all on the same rows, so the
    # patch dictionary's and the patch drawing's every-256 loops run (cjxl finds no screenshot area here unforced).
    cases.append(("synth-patches-line", "features", ["patches"], "vardct", "in.ppm", glyph_line(300),
                  ["-d", "1", "--patches=1"], None))
    # A gray image without XYB saves its LF frame's one plane as the three the VarDCT DC reads (rgb_from_gray).
    cases.append(("synth-lf-frame-gray", "filters", ["lf-frame", "grayscale", "no-colour-transform"], "vardct",
                  "in.pgm", pnm(picture(256, 192, 1, 255, 38), 255),
                  ["-d", "1", "--progressive_dc=1", "--disable_perceptual_optimizations"], None))
    return cases


def glyph_line(count):
    """A 12-pixel-pitch line of count identical 4x5 glyphs on a flat background, 32 rows high."""
    glyph = ["0110", "1001", "1111", "1001", "1001"]
    width = 12 * count
    rows = [[(235, 240, 230)] * width for _ in range(32)]
    for k in range(count):
        for gy, line in enumerate(glyph):
            for gx, bit in enumerate(line):
                if bit == "1":
                    rows[13 + gy][6 + (12 * k) + gx] = (20, 30, 90)
    return pnm(rows, 255)


def preview_input():
    """The preview synth-preview carries: a 21x13 picture of its own, so a decoder that shows the main image fails."""
    return pnm(picture(21, 13, 3, 255, 29), 255)


# -- Building rows ----------------------------------------------------------------------------------------------------

def decode_references(tools, directory, input_path, original_icc):
    """Runs djxl as the suite's conformance.py does and returns (metadata keys, frames, files written)."""
    meta = os.path.join(directory, ".meta.json")
    arguments = [input_path, os.path.join(directory, "reference_image.npy"),
                 f"--icc_out={os.path.join(directory, 'reference.icc')}", f"--metadata_out={meta}",
                 "--norender_spotcolors"]
    if original_icc:
        arguments.append(f"--orig_icc_out={os.path.join(directory, 'original.icc')}")
    tools.run("djxl", *arguments)
    with open(meta, encoding="utf-8") as f:
        decoded = json.load(f)
    os.remove(meta)
    bits, exps = jxlinfo_depths(tools.run("jxlinfo", "-v", input_path))
    metadata = {key: decoded[key] for key in METADATA_KEYS[:5]}
    metadata["bits_per_sample"], metadata["exp_bits_per_sample"] = bits, exps
    if len(bits) != 1 + len(metadata["extra_channel_type"]):
        raise CorpusError(f"{input_path}: jxlinfo lists {len(bits) - 1} extra channels, djxl "
                          f"{len(metadata['extra_channel_type'])}")
    return metadata, [frame["name"] for frame in decoded["frames"]]


def file_entries(directory, names):
    entries = []
    for name in names:
        path = os.path.join(directory, name)
        with open(path, "rb") as f:
            data = f.read()
        entries.append({"name": name, "sha256": sha256_bytes(data), "bytes": len(data)})
    return entries


def build_commit(tools, out, root, limits):
    rows = []
    with tempfile.TemporaryDirectory(prefix="jxl-generate-") as work:
        for case_id, area, features, mode, input_name, input_data, options, post in synthetic_cases():
            directory = os.path.join(out, "cases", case_id)
            os.makedirs(directory)
            source = os.path.join(work, f"{case_id}-{input_name}")
            write(source, input_data)
            encoded = os.path.join(work, f"{case_id}.jxl")
            tools.run("cjxl", source, encoded, "--quiet", *options)
            with open(encoded, "rb") as f:
                data = f.read()
            if post == "jxlp":
                data = split_jxlp(data, 3)
            elif post == "float16":
                data = in_codestream(data, as_float16)
            elif post == "ycbcr":
                data = in_codestream(data, lambda codestream: as_modular_ycbcr(codestream, [1, 1, 1]))
            elif post == "loops":
                data = in_codestream(data, lambda codestream: with_loops(codestream, 3))
            elif post == "canvas":
                data = in_codestream(data, lambda codestream: with_canvas(codestream, 40, 30))
            elif post in ("preview", "preview-large"):
                preview_source = os.path.join(work, f"{case_id}-preview.ppm")
                write(preview_source, preview_input() if post == "preview" else pnm(picture(60, 44, 3, 255, 23), 255))
                preview_jxl = os.path.join(work, f"{case_id}-preview.jxl")
                tools.run("cjxl", preview_source, preview_jxl, "--quiet", *options)
                with open(preview_jxl, "rb") as f:
                    data = with_preview(data, f.read())
                # djxl writes no preview: the preview's reference is its own codestream's, whose frame is the same.
                tools.run("djxl", preview_jxl, os.path.join(directory, "reference_preview.npy"))
            write(os.path.join(directory, "input.jxl"), data)
            metadata, frames = decode_references(tools, directory, os.path.join(directory, "input.jxl"), False)
            check_case(tools, case_id, directory, data, features, input_data, metadata, frames)
            limit = ({"rms_error": 0.0, "peak_error": 0.0} if mode == "lossless"
                     else AREA_LIMITS.get(area, limits[mode]) if mode == "vardct" else limits[mode])
            row = {
                "id": case_id, "set": "synthetic", "area": area, "features": features, "mode": mode,
                "origin": f"cjxl 0.11.2 {' '.join(options)} of a {input_name.split('.')[1].upper()} this script draws"
                          + {"jxlp": ", its jxlc box split into three jxlp boxes",
                             "float16": ", its BitDepth rewritten to 16-bit float (half-float sample patterns)",
                             "ycbcr": ", its frame header rewritten to modular YCbCr 4:4:4",
                             "loops": ", its AnimationHeader's num_loops rewritten to 3",
                             "preview": ", its header rewritten to carry a second drawn image's frame as its preview",
                             "preview-large": ", its header rewritten to carry a larger drawn image's frame as its "
                                              "preview",
                             "canvas": ", its image rewritten to 40x30 with its frame kept as a crop past it"}
                          .get(post, ""),
                "licence": "generated", "boxes": box_kinds(data),
                "files": file_entries(directory, ["input.jxl", "reference_image.npy", "reference.icc"]
                                      + (["reference_preview.npy"] if "preview" in features else [])),
                "frames": [{"name": name, **limit} for name in frames], "metadata": metadata,
            }
            if "preview" in features:
                row["preview"] = dict(limit)
            loops = animation_loops(tools, os.path.join(directory, "input.jxl"))
            if loops is not None:
                row["loops"] = loops
            if ("loops" in features) != (loops not in (None, 0)):
                raise CorpusError(f"{case_id}: num_loops {loops} with features {features}")
            rows.append(row)
        jpeg_root = os.path.join(root, "jpeg", "cases")
        jbrd = list(JBRD)
        jbrd.append(("jbrd-com-tail", JBRD_DERIVED_SOURCE, ["jbrd-com", "jbrd-tail"], "colour"))
        jbrd.append(("jbrd-icc", JBRD_DERIVED_SOURCE, ["jbrd-icc", "jbrd-app"], "colour"))
        jbrd.append(("jbrd-icc-enumerated", JBRD_DERIVED_SOURCE, ["jbrd-icc-enumerated", "jbrd-app"], "colour"))
        for case_id, source_id, features, pixel_area in jbrd:
            with open(os.path.join(jpeg_root, f"{source_id}.jpg"), "rb") as f:
                jpeg = f.read()
            if jpeg.startswith(generate.LFS_POINTER_PREFIX):
                raise CorpusError(f"conformance/jpeg/cases/{source_id}.jpg is a Git LFS pointer: fetch conformance/jpeg")
            if case_id == "jbrd-com-tail":
                jpeg = with_comment_and_tail(jpeg)
            elif case_id == "jbrd-icc":
                jpeg = with_icc(jpeg)
            plain = None
            if case_id == "jbrd-icc-enumerated":
                plain_source = os.path.join(work, f"{case_id}-plain.jpg")
                write(plain_source, jpeg)
                plain = os.path.join(work, f"{case_id}-plain.jxl")
                tools.run("cjxl", plain_source, plain, "--quiet", "--lossless_jpeg=1")
                srgb = os.path.join(work, f"{case_id}-srgb.icc")
                tools.run("djxl", plain, os.path.join(work, f"{case_id}-plain.png"), "--quiet", f"--icc_out={srgb}")
                with open(srgb, "rb") as f:
                    jpeg = with_icc(jpeg, f.read())
            directory = os.path.join(out, "cases", case_id)
            os.makedirs(directory)
            source = os.path.join(work, f"{case_id}.jpg")
            write(source, jpeg)
            encoded = os.path.join(directory, "input.jxl")
            tools.run("cjxl", source, encoded, "--quiet", "--lossless_jpeg=1")
            if plain is not None:
                with open(encoded, "rb") as f, open(plain, "rb") as g:
                    joined = with_enumerated_header(f.read(), g.read())
                write(encoded, joined)
            rebuilt = os.path.join(work, f"{case_id}-rebuilt.jpg")
            tools.run("djxl", encoded, rebuilt, "--quiet")
            with open(rebuilt, "rb") as f:
                if f.read() != jpeg:
                    raise CorpusError(f"{case_id}: djxl does not rebuild the source JPEG byte for byte")
            write(os.path.join(directory, "reconstructed.jpg"), jpeg)
            icc = "jbrd-icc" in features
            metadata, frames = decode_references(tools, directory, encoded, icc)
            with open(encoded, "rb") as f:
                data = f.read()
            if "jbrd" not in box_kinds(data):
                raise CorpusError(f"{case_id}: cjxl wrote no jbrd box")
            names = ["input.jxl", "reference_image.npy", "reference.icc", "reconstructed.jpg"]
            rows.append({
                "id": case_id, "set": "jbrd", "area": "jbrd", "pixelArea": pixel_area, "features": features,
                "mode": "jpeg",
                "origin": f"cjxl 0.11.2 --lossless_jpeg=1 of conformance/jpeg/cases/{source_id}.jpg"
                          + {"jbrd-com-tail": " with a COM segment after APP0 and 64 bytes after EOI",
                             "jbrd-icc": " with icc/gamma-1.8.icc in an APP2 segment after APP0",
                             "jbrd-icc-enumerated": " with libjxl's sRGB profile in an APP2 segment after APP0, its "
                                                    "codestream header that of the same JPEG without the profile "
                                                    "(sRGB, no ICC)"}.get(case_id, ""),
                "licence": "conformance/jpeg", "boxes": box_kinds(data),
                "files": file_entries(directory, names + (["original.icc"] if icc else [])),
                "frames": [{"name": name, **limits["jpeg"]} for name in frames], "metadata": metadata,
                "reconstructedJpeg": True, "originalIcc": icc,
            })
    return rows


def animation_loops(tools, path):
    """jxlinfo's num_loops for an animated file (0 loops forever), None for a still one."""
    info = tools.run("jxlinfo", "-v", path).splitlines()
    if "have_animation: 1" not in info:
        return None
    return int(next(line for line in info if line.startswith("num_loops:")).split()[1])


def check_case(tools, case_id, directory, data, features, input_data, metadata, frames):
    """What each feature claims, checked against the encoded file and djxl's references."""
    kinds = box_kinds(data)
    with open(os.path.join(directory, "reference_image.npy"), "rb") as f:
        npy = f.read()
    shape = npy_shape(npy)
    if shape[0] != len(frames):
        raise CorpusError(f"{case_id}: {shape[0]} reference frames, djxl reports {len(frames)}")
    if "jxlp" in features and kinds.count("jxlp") != 3:
        raise CorpusError(f"{case_id}: boxes {kinds}")
    if "brob" in features and "brob" not in kinds:
        raise CorpusError(f"{case_id}: no brob box in {kinds}")
    if "float16" in features:
        if metadata["bits_per_sample"] != [16] or metadata["exp_bits_per_sample"] != [5]:
            raise CorpusError(f"{case_id}: depth {metadata['bits_per_sample']}/{metadata['exp_bits_per_sample']}")
        stored = pnm_samples(input_data)
        decoded = npy_floats(npy)
        expected = [struct.unpack("<e", struct.pack("<H", v))[0] for v in stored]
        if list(decoded) != expected:
            raise CorpusError(f"{case_id}: djxl's samples are not the half floats the image stores")
    if "Alpha" in metadata["extra_channel_type"]:
        info = tools.run("jxlinfo", "-v", os.path.join(directory, "input.jxl"))
        premultiplied = [line.split()[1] == "1" for line in info.splitlines()
                         if line.strip().startswith("alpha_premultiplied:")]
        if any(premultiplied) != ("alpha-premultiplied" in features):
            raise CorpusError(f"{case_id}: alpha_premultiplied {premultiplied} with features {features}")
    if "depth" in features and metadata["extra_channel_type"] != ["Depth", "Thermal"]:
        raise CorpusError(f"{case_id}: extra channels {metadata['extra_channel_type']}")
    for feature in features:
        if feature.startswith("orientation-"):
            orientation = int(feature.split("-")[1])
            info = tools.run("jxlinfo", "-v", os.path.join(directory, "input.jxl"))
            line = next(line for line in info.splitlines() if line.startswith("Orientation:"))
            if int(line.split()[1]) != orientation:
                raise CorpusError(f"{case_id}: {line}")
            width, height = (24, 40) if orientation > 4 else (40, 24)
            if shape[1:3] != [height, width]:
                raise CorpusError(f"{case_id}: reference shape {shape}")
    if "preview" in features:
        info = tools.run("jxlinfo", "-v", os.path.join(directory, "input.jxl"))
        with open(os.path.join(directory, "reference_preview.npy"), "rb") as f:
            preview_shape = npy_shape(f.read())
        width, height = (60, 44) if "preview-large" in features else (21, 13)
        if f"Preview image: {width}x{height}" not in info.splitlines() or preview_shape != [1, height, width, 3]:
            raise CorpusError(f"{case_id}: preview {preview_shape}, jxlinfo {info.splitlines()}")
    if "crop-over-canvas" in features:
        info = tools.run("jxlinfo", "-v", os.path.join(directory, "input.jxl"))
        placed = [line for line in info.splitlines() if line.startswith("frame:")]
        if "Intrinsic dimensions: 40x30" not in info.splitlines() or shape[1:3] != [30, 40] or len(placed) > 1:
            raise CorpusError(f"{case_id}: reference shape {shape}, jxlinfo {info.splitlines()}")
    if "crop-empty-canvas" in features:
        info = tools.run("jxlinfo", "-v", os.path.join(directory, "input.jxl"))
        placed = [line for line in info.splitlines() if line.startswith("frame:")]
        if len(frames) != 3 or len(placed) != 3 or "full image size" not in placed[0] or not all(
                "at position" in line for line in placed[1:]):
            raise CorpusError(f"{case_id}: frames {placed}")


def pnm_samples(data):
    fields, pos = [], 2
    while len(fields) < 3:
        while data[pos:pos + 1].isspace():
            pos += 1
        start = pos
        while not data[pos:pos + 1].isspace():
            pos += 1
        fields.append(int(data[start:pos]))
    body = data[pos + 1:]
    return struct.unpack(f">{len(body) // 2}H", body)


# -- The suite -------------------------------------------------------------------------------------------------------

def suite_text(path, work):
    target = os.path.join(work, path.replace("/", "_"))
    generate.download(SUITE_RAW.format(commit=SUITE_COMMIT, path=path), target)
    with open(target, "rb") as f:
        return f.read()


def suite_rows(work):
    ids = suite_text(SUITE_LIST, work).decode().split()
    if sorted(ids) != sorted(SUITE_CASES):
        raise CorpusError(f"{SUITE_LIST} lists {sorted(ids)}; SUITE_CASES names {sorted(SUITE_CASES)}")
    rows = []
    for case_id in ids:
        area, features, mode, image_licence = SUITE_CASES[case_id]
        test_bytes = suite_text(f"testcases/{case_id}/test.json", work)
        test = json.loads(test_bytes)
        blobs = test.get("sha256sums", {})
        names = list(SUITE_FILES)
        if "original_icc" in test:
            names.append("original.icc")
        if "reconstructed_jpeg" in test:
            names.append("reconstructed.jpg")
        if "preview" in test:
            names.append("reference_preview.npy")
        extra = sorted(set(blobs) - set(names))
        if extra:
            raise CorpusError(f"{case_id}: test.json pins files no row reads: {extra}")
        files = []
        for name in names:
            if name in blobs:
                url = SUITE_OBJECT.format(sha256=blobs[name])
                path = generate.fetch({"url": url, "sha256": blobs[name]})
                with open(path, "rb") as f:
                    data = f.read()
            else:
                url = SUITE_RAW.format(commit=SUITE_COMMIT, path=f"testcases/{case_id}/{name}")
                data = test_bytes if name == "test.json" else suite_text(f"testcases/{case_id}/{name}", work)
            files.append({"name": name, "sha256": sha256_bytes(data), "bytes": len(data), "fetch": {"url": url}})
            if name == "reference_image.npy":
                shape = npy_shape(data)
        if shape[0] != len(test["frames"]):
            raise CorpusError(f"{case_id}: reference holds {shape[0]} frames, test.json {len(test['frames'])}")
        row = {
            "id": case_id, "set": "suite", "area": area, "features": features, "mode": mode,
            "origin": f"libjxl conformance suite {SUITE_COMMIT[:12]} testcases/{case_id}",
            "licence": SUITE_LICENCE, "files": files, "referenceShape": shape,
            "frames": test["frames"], "metadata": {key: test[key] for key in METADATA_KEYS},
        }
        if image_licence:
            row["imageLicence"] = image_licence
        if case_id in SUITE_PIXEL_AREAS:
            row["pixelArea"] = SUITE_PIXEL_AREAS[case_id]
        if "preview" in test:
            row["preview"] = test["preview"]
        if "reconstructed_jpeg" in test:
            row["reconstructedJpeg"] = True
        if "original_icc" in test:
            row["originalIcc"] = True
        rows.append(row)
    return rows


# The areas whose synthetic VarDCT cases the owner loosened (D16), over the mode's limit: the peak of vardct, filters
# and features (owner choice 2 of the JPEG XL plan, phases 6, 7 and 9), because djxl's AVX2 AdjustQuantBias divides
# through an approximate reciprocal and the edge-preserving filter and the upsampling kernels amplify what that leaves;
# colour's peak and RMSE (owner choice 4, phase 8), because the PQ, HLG and DCI curves are steep near zero and amplify
# the same difference.
_OWNER_CHOICE_2 = {"rms_error": 3.815e-06, "peak_error": 0.0001, "from": "owner choice 2"}
_OWNER_CHOICE_4 = {"rms_error": 3e-05, "peak_error": 0.0013, "from": "owner choice 4"}
AREA_LIMITS = {"vardct": _OWNER_CHOICE_2, "filters": _OWNER_CHOICE_2, "colour": _OWNER_CHOICE_4,
               "features": _OWNER_CHOICE_2}


def mode_limits(rows):
    """D16: the tightest limit the suite states for each mode, from the suite cases whose mode its README names."""
    limits = {}
    for mode in ("vardct", "jpeg"):
        frames = [(frame["rms_error"], frame["peak_error"], row["id"]) for row in rows if row["mode"] == mode
                  for frame in row["frames"]]
        rms, peak, case_id = min(frames)
        if any(frame[0] < rms or frame[1] < peak for frame in frames):
            raise CorpusError(f"no single tightest {mode} limit: {case_id}'s ({rms}, {peak}) is not below every other")
        limits[mode] = {"rms_error": rms, "peak_error": peak, "from": case_id}
    return limits


# -- Writing ---------------------------------------------------------------------------------------------------------

def tool_pin():
    pin = generate.metadata_pins()["libjxl"]
    return {"version": pin["version"], "url": pin["url"], "sha256": pin["sha256"], "pins": "tools/conformance/metadata_tools.json libjxl"}


def write_corpus(out, rows, source):
    os.makedirs(out, exist_ok=True)
    generate.write_json(os.path.join(out, "cases.json"), {"schemaVersion": 1, "cases": rows})
    generate.write_json(os.path.join(out, "source.json"), source)


def generate_corpus(name, out, root):
    if os.path.lexists(out):
        raise CorpusError(f"out-dir exists: {out}")
    with tempfile.TemporaryDirectory(prefix="jxl-suite-") as work:
        suite = suite_rows(work)
    limits = mode_limits(suite)
    common = {
        "generator": "tools/conformance/jxl_generate.py",
        "suite": {"repository": SUITE_REPOSITORY, "commit": SUITE_COMMIT, "list": SUITE_LIST,
                  "licence": SUITE_LICENCE, "objects": SUITE_OBJECT.replace("{sha256}", "<sha256>")},
        "areas": list(AREAS),
        "limits": {"lossless": {"rms_error": 0.0, "peak_error": 0.0}, **limits},
        "limitsNote": "synthetic lossless cases must match exactly; a lossy one takes the tightest limit the suite "
                      "states for its mode (the from case), written once and loosened only by the owner (D16)",
        "areaLimits": AREA_LIMITS,
        "areaLimitsNote": "a VarDCT-mode row of an area the owner loosened takes its area's limit over its mode's: "
                          "the peak, because djxl's AVX2 AdjustQuantBias divides through an approximate reciprocal and "
                          "the port divides exactly, and the edge-preserving filter and the upsampling kernels amplify "
                          "what that leaves; for colour the RMSE too, because the PQ, HLG and DCI curves amplify it "
                          "near zero",
    }
    if name == "jpeg-xl-full":
        source = {"set": "nightly", **common, "fetched": True, "cases": len(suite), "excluded": SUITE_EXCLUDED,
                  "bytes": sum(f["bytes"] for row in suite for f in row["files"]),
                  "note": "only source.json and cases.json are committed; generate.py jpeg-xl-full --materialize "
                          "fetches each file by its row's URL into cases/<id>/ and checks its sha256",
                  "reference": "the suite's own references; the decoder each was made with is not recorded in the "
                               "suite (see the conformance README's JPEG XL section for djxl 0.11.2's run of it)"}
        write_corpus(out, suite, source)
        return
    staging = out + ".partial"
    if os.path.lexists(staging):
        shutil.rmtree(staging)
    os.makedirs(staging)
    tools = Tools()
    rows = build_commit(tools, staging, root, limits)
    total = sum(f["bytes"] for row in rows for f in row["files"])
    if total > COMMIT_BYTE_CAP:
        raise CorpusError(f"jpeg-xl is {total} bytes, above its {COMMIT_BYTE_CAP}-byte cap")
    source = {"set": "commit", **common, "tools": tool_pin(), "byteCap": COMMIT_BYTE_CAP, "bytes": total,
              "cases": len(rows),
              "reference": "djxl 0.11.2 <input.jxl> reference_image.npy --icc_out=reference.icc --norender_spotcolors "
                           "(--orig_icc_out=original.icc where the file embeds a profile), as the suite's "
                           "conformance.py runs a decoder; metadata keys from djxl's --metadata_out and jxlinfo -v's "
                           "bit depths; made on an x86-64 host with AVX2",
              "jpeg": "tests/assets/verification/conformance/jpeg/cases (the jbrd-* sources)"}
    write_corpus(staging, rows, source)
    os.replace(staging, out)


def materialize(name, target, root):
    with open(os.path.join(root, name, "cases.json"), encoding="utf-8") as f:
        rows = json.load(f)["cases"]
    count = 0
    for row in rows:
        for entry in row["files"]:
            fetch = entry.get("fetch")
            if not fetch:
                continue
            path = generate.fetch({"url": fetch["url"], "sha256": entry["sha256"]})
            destination = os.path.join(target, "cases", row["id"], entry["name"])
            os.makedirs(os.path.dirname(destination), exist_ok=True)
            shutil.copyfile(path, destination)
            count += 1
    print(f"::notice::materialized {count} files of {name} into {target}")


def main(argv):
    parser = argparse.ArgumentParser(prog="jxl_generate.py")
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--corpus", choices=CORPORA)
    mode.add_argument("--materialize", nargs=2, metavar=("NAME", "DIR"))
    mode.add_argument("--inputs", action="store_true")
    parser.add_argument("--out")
    parser.add_argument("--root", default=DEFAULT_ROOT)
    args = parser.parse_args(argv)
    if args.inputs:
        # The committed files the commit set's generator reads: the jbrd-* sources.
        for source_id in sorted({source for _, source, _, _ in JBRD} | {JBRD_DERIVED_SOURCE}):
            print(f"tests/assets/verification/conformance/jpeg/cases/{source_id}.jpg")
        print(os.path.relpath(JBRD_ICC, ROOT).replace(os.sep, "/"))
        return 0
    if args.materialize:
        if args.materialize[0] != "jpeg-xl-full":
            parser.error("only jpeg-xl-full is materialized")
        materialize(args.materialize[0], os.path.abspath(args.materialize[1]), args.root)
        return 0
    if not args.out:
        parser.error("--corpus needs --out")
    generate_corpus(args.corpus, os.path.abspath(args.out), args.root)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv[1:]))
    except (CorpusError, generate.GenerateError, OSError) as error:
        print(f"::error::{error}", file=sys.stderr)
        sys.exit(1)
