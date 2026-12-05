#!/usr/bin/env python3
"""Writes the webp conformance inputs: bitstreams from the pinned libwebp's cwebp and img2webp, framed and damaged by
a Python RIFF writer so every size and pad byte is exact.

webp_generate.py --out <dir> [--probes] [--tools <dir>]

Writes <dir>/<id>.webp per case and <dir>/cases.json, [{"id", "frames": n, "loopCount": l|null, "durationsMs": [...],
"expect": "decode" | "refuse" | "unsupported", "warnings": [...], "incremental": bool}], sorted by id: the decoder's
expected answer, which is libwebp's wherever the Ruling 17 record (webp_ruling17.json) does not exclude the case.
--probes writes only the probes of spec Ruling 17, ids r17-<row>-<what>, each isolating one row; without it the
conformance/webp corpus is written: the probes (less PROBES_NOT_IN_CORPUS) and the matrix groups. --tools names the
directory holding cwebp, img2webp and webp_partitions; without it the libwebp recipe of generate.py builds them
(cached). The output is a function of the pinned tools alone: the source images are computed (noise from fixed seeds),
the tools run single-threaded, and no time is read.
"""

import argparse
import json
import os
import random
import re
import shutil
import struct
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
TRUNCATED, CORRUPT = "webp.truncated", "webp.corrupt-frame-data"
TOOL_TIMEOUT_SECONDS = 120
STILL_SIZE = (32, 48)
ANIM_SIZE = (24, 24)


# ---- RIFF framing --------------------------------------------------------------------------------------------------

def chunk(fourcc, payload, pad=True):
    """One RIFF chunk: fourcc, little-endian payload size, payload, and a zero pad byte after an odd payload."""
    data = fourcc.encode("ascii") + struct.pack("<I", len(payload)) + payload
    return data + (b"\0" if pad and len(payload) % 2 else b"")


def riff(body, size=None):
    """RIFF, the size (the body's length plus 4 for WEBP unless given), WEBP, body."""
    return b"RIFF" + struct.pack("<I", len(body) + 4 if size is None else size) + b"WEBP" + body


def chunks_of(data):
    """The (fourcc, payload) pairs of a well-formed WebP file, in order."""
    out, at = [], 12
    while at + 8 <= len(data):
        fourcc = data[at:at + 4].decode("ascii")
        size = struct.unpack("<I", data[at + 4:at + 8])[0]
        out.append((fourcc, data[at + 8:at + 8 + size]))
        at += 8 + size + (size & 1)
    return out


def payload(data, fourcc):
    return next(p for f, p in chunks_of(data) if f == fourcc)


def u24(value):
    return struct.pack("<I", value)[:3]


def vp8x(flags, width, height):
    """VP8X: flags byte (ICC 0x20, alpha 0x10, EXIF 0x08, XMP 0x04, animation 0x02), three reserved bytes, the canvas
    sides minus one in 24 bits each."""
    return chunk("VP8X", bytes([flags, 0, 0, 0]) + u24(width - 1) + u24(height - 1))


ICC, ALPHA, EXIF, XMP, ANIMATION = 0x20, 0x10, 0x08, 0x04, 0x02


def anim(loop_count, background=0):
    return chunk("ANIM", struct.pack("<IH", background, loop_count))


def anmf(x, y, width, height, duration, blend, dispose, frame_chunks):
    """ANMF: offsets halved, sides minus one, duration in 24 bits, then the flags byte (bit 1 set: do not blend, bit 0
    set: dispose to background), then the frame's ALPH and bitstream chunks."""
    flags = (0 if blend else 2) | (1 if dispose else 0)
    header = u24(x // 2) + u24(y // 2) + u24(width - 1) + u24(height - 1) + u24(duration) + bytes([flags])
    return chunk("ANMF", header + frame_chunks)


# ---- Source images and the pinned tools ----------------------------------------------------------------------------

def write_pam(path, width, height, pixel):
    with open(path, "wb") as f:
        f.write(f"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n".encode())
        f.write(bytes(v for y in range(height) for x in range(width) for v in pixel(x, y)))


def gradient(x, y):
    return ((x * 37 + y * 11) & 255, (x * 5 + y * 29) & 255, (x * y * 3 + 64) & 255, 255)


def translucent(x, y):
    r, g, b, _ = gradient(x, y)
    return (r, g, b, (x * 8 + y * 5) & 255)


def frame_pixel(k):
    def pixel(x, y):
        return ((x * 20 + k * 70) & 255, (y * 20 + k * 40) & 255, (k * 90) & 255, 255 if (x + y + k) % 5 else 160)
    return pixel


class Tools:
    def __init__(self, directory, work):
        self.directory = directory
        self.work = work

    def run(self, name, *args):
        result = subprocess.run([os.path.join(self.directory, name), *args], capture_output=True, text=True,
                                timeout=TOOL_TIMEOUT_SECONDS)
        if result.returncode != 0:
            raise RuntimeError(f"{name} {' '.join(args)} exited {result.returncode}: {result.stderr.strip()}")

    def source(self, name, width, height, pixel):
        path = os.path.join(self.work, f"{name}.pam")
        if not os.path.exists(path):
            write_pam(path, width, height, pixel)
        return path

    def cwebp(self, name, source, *options):
        out = os.path.join(self.work, f"{name}.webp")
        self.run("cwebp", "-quiet", *options, source, "-o", out)
        with open(out, "rb") as f:
            return f.read()

    def cwebp_verbose(self, name, source, *options):
        """cwebp with -v: the file and the encoder's report (stderr), which names the lossless features and the
        colour cache bits it chose."""
        out = os.path.join(self.work, f"{name}.webp")
        result = subprocess.run([os.path.join(self.directory, "cwebp"), "-v", *options, source, "-o", out],
                                capture_output=True, text=True, timeout=TOOL_TIMEOUT_SECONDS)
        if result.returncode != 0:
            raise RuntimeError(f"cwebp -v {' '.join(options)} exited {result.returncode}: {result.stderr.strip()}")
        with open(out, "rb") as f:
            return f.read(), result.stderr

    def partitions(self, name, source, count):
        out = os.path.join(self.work, f"{name}.webp")
        self.run("webp_partitions", source, out, str(count))
        with open(out, "rb") as f:
            return f.read()

    def img2webp(self, name, frames, options, durations, loop=0):
        out = os.path.join(self.work, f"{name}.webp")
        args = ["-loop", str(loop), *options]
        for source, duration in zip(frames, durations):
            args += ["-d", str(duration), source]
        self.run("img2webp", *args, "-o", out)
        with open(out, "rb") as f:
            return f.read()


def default_tools():
    sys.path.insert(0, HERE)
    import generate  # noqa: E402

    with open(os.path.join(generate.DEFAULT_ROOT, "webp", "source.json"), encoding="utf-8") as f:
        return os.path.dirname(generate.build_libwebp(json.load(f))["cwebp"])


# ---- Probes of spec Ruling 17 --------------------------------------------------------------------------------------

def case(cid, data, expect, frames=1, loop=None, durations=None, warnings=(), incremental=False):
    return cid, data, {"id": cid, "frames": frames, "loopCount": loop,
                       "durationsMs": list(durations) if durations is not None else [0] * frames, "expect": expect,
                       "warnings": list(warnings), "incremental": incremental}


def vp8l_bits(fields):
    """Packs (value, width) fields least significant bit first, as a VP8L stream is read."""
    out, acc, count = bytearray(), 0, 0
    for value, width in fields:
        acc |= value << count
        count += width
        while count >= 8:
            out.append(acc & 255)
            acc >>= 8
            count -= 8
    if count:
        out.append(acc & 255)
    return bytes(out)


def vp8l_header(width, height, alpha=False, version=0):
    return vp8l_bits([(0x2F, 8), (width - 1, 14), (height - 1, 14), (int(alpha), 1), (version, 3)])


def probes(tools):
    w, h = STILL_SIZE
    opaque = tools.source("opaque", w, h, gradient)
    alpha = tools.source("alpha", w, h, translucent)
    lossy = tools.cwebp("lossy", opaque, "-q", "75", "-m", "4")
    lossless = tools.cwebp("lossless", opaque, "-lossless", "-z", "6")
    lossy_alpha = tools.cwebp("lossy-alpha", alpha, "-q", "75", "-m", "4", "-alpha_q", "100")
    lossless_alpha = tools.cwebp("lossless-alpha", alpha, "-lossless", "-z", "6")
    vp8, vp8l, alph = payload(lossy, "VP8 "), payload(lossless, "VP8L"), payload(lossy_alpha, "ALPH")
    vp8l_alpha = payload(lossless_alpha, "VP8L")

    aw, ah = ANIM_SIZE
    sources = [tools.source(f"frame-{k}", aw, ah, frame_pixel(k)) for k in range(3)]
    animation = tools.img2webp("anim", sources, ["-lossless"], (40, 70, 100), loop=3)
    frames = [p for f, p in chunks_of(animation) if f == "ANMF"]
    frame_bits = [p[16:] for p in frames]

    def still_vp8x(flags, image_chunks, before=b"", after=b"", size=None, canvas=(w, h)):
        return riff(vp8x(flags, *canvas) + before + image_chunks + after, size)

    def animated(frame_list, flags=ANIMATION, loop=3, before=b"", between=b"", after=b"", size=None, canvas=None):
        cw, ch = canvas or (aw, ah)
        body = vp8x(flags, cw, ch) + before + anim(loop) + between + b"".join(frame_list) + after
        return riff(body, size)

    def frame(k, x=0, y=0, width=aw, height=ah, duration=None, blend=True, dispose=False, bits=None):
        return anmf(x, y, width, height, (40, 70, 100)[k] if duration is None else duration, blend, dispose,
                    frame_bits[k] if bits is None else bits)

    anim3 = (40, 70, 100)
    out = []
    add = out.append

    # (a) the RIFF size: odd and equal to the file (a one-byte pad absent), larger than the file, smaller than it.
    body = chunk("VP8L", vp8l)
    add(case("r17-a-riff-odd", riff(body + b"\0", len(body) + 4 + 1), "decode"))
    add(case("r17-a-riff-larger", riff(body, len(body) + 4 + 100), "decode", warnings=[TRUNCATED], incremental=True))
    add(case("r17-a-riff-smaller", riff(body) + b"\0" * 8, "decode"))
    add(case("r17-a-anim-riff-smaller", animated([frame(k) for k in range(3)]) + b"\0" * 8, "decode", 3, 3, anim3))

    # (b) an odd chunk and its pad byte; the last chunk odd with its pad byte missing.
    xmp = b"<x:xmpmeta odd='1'/>!"
    add(case("r17-b-odd-pad", still_vp8x(XMP, chunk("VP8L", vp8l), after=chunk("XMP ", xmp)), "decode"))
    unpadded = vp8x(XMP, w, h) + chunk("VP8L", vp8l) + chunk("XMP ", xmp, pad=False)
    add(case("r17-b-missing-final-pad", riff(unpadded), "decode"))

    # (c) unknown chunks at the top level and inside an ANMF.
    add(case("r17-c-unknown-top", still_vp8x(0, chunk("VP8L", vp8l), before=chunk("ABCD", b"xyz")), "decode"))
    # RFC 9649 places a frame's unknown chunks after its bitstream; the other placement is probed too.
    after = frame(1, bits=frame_bits[1] + chunk("ABCD", b"inside"))
    add(case("r17-c-unknown-anmf-after", animated([frame(0), after, frame(2)]), "decode", 3, 3, anim3))
    before = frame(1, bits=chunk("ABCD", b"inside") + frame_bits[1])
    add(case("r17-c-unknown-anmf-before", animated([frame(0), before, frame(2)]), "refuse"))

    # (d) VP8X flags that disagree with the chunks present.
    add(case("r17-d-alpha-flag-no-alph", still_vp8x(ALPHA, chunk("VP8 ", vp8)), "decode"))
    add(case("r17-d-alph-no-flag", still_vp8x(0, chunk("ALPH", alph) + chunk("VP8 ", vp8)), "decode"))
    add(case("r17-d-anim-flag-no-anim", still_vp8x(ANIMATION, chunk("VP8L", vp8l)), "refuse"))
    add(case("r17-d-anmf-no-flag", animated([frame(k) for k in range(3)], flags=0), "refuse"))
    add(case("r17-d-icc-flag-no-iccp", still_vp8x(ICC, chunk("VP8L", vp8l)), "decode"))

    # (e) a still whose VP8X canvas differs from its bitstream.
    add(case("r17-e-canvas-mismatch", still_vp8x(0, chunk("VP8L", vp8l), canvas=(w + 1, h)), "refuse"))

    # (f) ANMF frames partly and wholly outside the canvas (a zero side cannot be written: sides are stored minus 1).
    add(case("r17-f-frame-partly-outside", animated([frame(0), frame(1, x=12), frame(2)]), "refuse"))
    add(case("r17-f-frame-wholly-outside", animated([frame(0), frame(1, x=aw + 2), frame(2)]), "refuse"))

    # (g) ALPH beside VP8L; ALPH with an unknown compression method, pre-processing value or reserved bits.
    add(case("r17-g-alph-vp8l", still_vp8x(ALPHA, chunk("ALPH", alph) + chunk("VP8L", vp8l)), "decode"))
    for name, header in (("method-2", (alph[0] & ~0x03) | 0x02), ("method-3", (alph[0] & ~0x03) | 0x03),
                         ("preprocessing-3", (alph[0] & ~0x30) | 0x30), ("reserved-3", (alph[0] & ~0xC0) | 0xC0)):
        damaged = bytes([header]) + alph[1:]
        add(case(f"r17-g-alph-{name}", still_vp8x(ALPHA, chunk("ALPH", damaged) + chunk("VP8 ", vp8)), "refuse"))

    # (h) a VP8 inter frame, a VP8 version above 3, a VP8L version other than 0.
    inter = bytes([vp8[0] | 0x01]) + vp8[1:]
    add(case("r17-h-vp8-inter", riff(chunk("VP8 ", inter)), "unsupported"))
    version4 = bytes([(vp8[0] & ~0x0E) | (4 << 1)]) + vp8[1:]
    add(case("r17-h-vp8-version-4", riff(chunk("VP8 ", version4)), "unsupported"))
    v1 = bytes([vp8l[0], vp8l[1], vp8l[2], vp8l[3], (vp8l[4] & 0x1F) | (1 << 5)]) + vp8l[5:]
    add(case("r17-h-vp8l-version-1", riff(chunk("VP8L", v1)), "unsupported"))

    # (i) duplicate ICCP, EXIF, XMP and ANIM: the first kept.
    icc_a, icc_b = b"icc-profile-first!", b"icc-profile-second"
    add(case("r17-i-dup-iccp", still_vp8x(ICC, chunk("VP8L", vp8l), before=chunk("ICCP", icc_a) + chunk("ICCP", icc_b)),
             "decode"))
    exif_a, exif_b = b"II*\0\x08\0\0\0\0\0", b"MM\0*\0\0\0\x08\0\0"
    add(case("r17-i-dup-exif", still_vp8x(EXIF, chunk("VP8L", vp8l), after=chunk("EXIF", exif_a) + chunk("EXIF", exif_b)),
             "decode"))
    add(case("r17-i-dup-xmp", still_vp8x(XMP, chunk("VP8L", vp8l), after=chunk("XMP ", b"<a/>") + chunk("XMP ", b"<b/>")),
             "decode"))
    add(case("r17-i-dup-anim", animated([frame(k) for k in range(3)], between=anim(5)), "decode", 3, 3, anim3))

    # (j) an EXIF chunk that starts with Exif\0\0.
    add(case("r17-j-exif-prefix", still_vp8x(EXIF, chunk("VP8L", vp8l), after=chunk("EXIF", b"Exif\0\0" + exif_a)),
             "decode"))

    # (k) the first frame's blend and dispose flags, and a duration of 0.
    add(case("r17-k-first-blend-dispose", animated([frame(0, blend=True, dispose=True), frame(1), frame(2)]), "decode",
             3, 3, anim3))
    add(case("r17-k-zero-duration", animated([frame(0), frame(1, duration=0), frame(2)]), "decode", 3, 3,
             (40, 0, 100)))

    # (l) where the input can end. Stills are decoded incrementally; cut animations keep their complete frames.
    icc = b"\x00" * 40
    with_meta = still_vp8x(ICC | ALPHA, chunk("ALPH", alph) + chunk("VP8 ", vp8), before=chunk("ICCP", icc))
    alph_at = with_meta.index(b"ALPH")
    vp8_at = with_meta.index(b"VP8 ", alph_at)
    lossless_file = riff(chunk("VP8L", vp8l))
    for name, data in (("riff-header", with_meta[:7]), ("vp8x", with_meta[:20]), ("meta", with_meta[:30 + 20]),
                       ("alph", with_meta[:alph_at + 8 + len(alph) // 2]),
                       ("vp8-header", with_meta[:vp8_at + 8 + 6]),
                       ("vp8-quarter", with_meta[:vp8_at + 8 + len(vp8) // 4]),
                       ("vp8-half", with_meta[:vp8_at + 8 + len(vp8) // 2]),
                       ("vp8-last", with_meta[:-1]),
                       ("vp8l-quarter", lossless_file[:20 + len(vp8l) // 4]),
                       ("vp8l-half", lossless_file[:20 + len(vp8l) // 2]),
                       ("vp8l-last", lossless_file[:-1])):
        # A cut before the bitstream header is complete leaves libwebp nothing to output: refused (A7).
        refused = name in ("riff-header", "vp8x", "meta", "alph", "vp8-header")
        add(case(f"r17-l-still-{name}", data, "refuse" if refused else "decode",
                 warnings=[] if refused else [TRUNCATED], incremental=True))
    full = animated([frame(k) for k in range(3)])
    first = full.index(b"ANMF")
    second = full.index(b"ANMF", first + 8)
    third = full.index(b"ANMF", second + 8)
    for name, cut, count in (("frame0-data", first + 8 + 16 + 20, 1), ("between", second, 1),
                             ("anmf-header", second + 8 + 6, 1), ("frame1-data", second + 8 + 16 + 20, 1),
                             ("frame2-data", third + 8 + 16 + 20, 2)):
        add(case(f"r17-l-anim-{name}", full[:cut], "decode", count, 3, anim3[:count], warnings=[TRUNCATED]))

    # (m) bitstreams that end early inside a complete chunk, invalid codes, and a VP8 partition's final byte.
    add(case("r17-m-vp8l-short", riff(chunk("VP8L", vp8l[:len(vp8l) // 2])), "refuse"))
    # A 1x1 image, no transform, no colour cache, no meta codes, then a normal code whose code-length code lengths
    # are all zero: no valid tree.
    invalid = vp8l_header(1, 1) + vp8l_bits([(0, 1), (0, 1), (0, 1), (0, 1), (0, 4)] + [(0, 3)] * 4 + [(0, 8)] * 4)
    add(case("r17-m-vp8l-invalid-code", riff(chunk("VP8L", invalid)), "refuse"))
    add(case("r17-m-vp8-short", riff(chunk("VP8 ", vp8[:len(vp8) // 2])), "refuse"))
    for trim in range(1, 9):
        # VP8LoadFinalBytes reads one zero byte past the end before it reports the end of data.
        add(case(f"r17-m-vp8-trim{trim}", riff(chunk("VP8 ", vp8[:-trim])), "decode" if trim <= 3 else "refuse"))
    too_long = bytearray(vp8)
    first_size = (too_long[0] | too_long[1] << 8 | too_long[2] << 16) >> 5
    bits = (too_long[0] | too_long[1] << 8 | too_long[2] << 16) & 0x1F
    grown = ((first_size + len(vp8)) << 5) | bits
    too_long[0:3] = bytes([grown & 255, (grown >> 8) & 255, (grown >> 16) & 255])
    add(case("r17-m-vp8-partition0-overrun", riff(chunk("VP8 ", bytes(too_long))), "refuse"))
    add(case("r17-m-anim-vp8l-invalid", animated([frame(0), frame(1, bits=chunk("VP8L", invalid[:5] + b"\0" * 8)),
                                                  frame(2)]), "decode", 3, 3, anim3, warnings=[CORRUPT]))

    # (n) a complete file with a malformed or overrunning chunk, or stray bytes, after the image.

    overrun = chunk("VP8 ", vp8) + b"EXIF" + struct.pack("<I", 1000) + b"\0" * 10
    add(case("r17-n-still-overrun", riff(overrun), "decode"))
    add(case("r17-n-still-stray", riff(chunk("VP8 ", vp8) + b"\x01\x02\x03"), "decode"))
    add(case("r17-n-still-malformed", riff(chunk("VP8 ", vp8) + b"\xff\xfe\xfd\xfc\xff\xff\xff\xff"), "decode"))
    meta_then_overrun = vp8x(EXIF, w, h) + chunk("EXIF", exif_a) + chunk("VP8 ", vp8) + b"XMP " + struct.pack("<I", 999)
    add(case("r17-n-still-meta-kept", riff(meta_then_overrun), "decode"))
    frames_body = [frame(k) for k in range(3)]
    last = frames_body[2]
    overrunning = last[:4] + struct.pack("<I", struct.unpack("<I", last[4:8])[0] + 64) + last[8:]
    add(case("r17-n-anim-anmf-overrun", animated(frames_body[:2] + [overrunning]), "decode", 2, 3, anim3[:2],
             warnings=[TRUNCATED]))
    add(case("r17-n-anim-stray", animated(frames_body, after=b"\x01\x02\x03"), "decode", 3, 3, anim3))
    add(case("r17-n-anim-chunk-overrun", animated(frames_body, after=b"XMP " + struct.pack("<I", 500)), "decode", 3, 3,
             anim3))

    # (o) frame 2 of 3 with a structurally invalid complete ANMF chunk.
    good = frame_bits[1]
    sub_size = struct.unpack("<I", good[4:8])[0]
    defects = {
        "short-payload": anmf_raw(b"\0" * 10),
        "no-bitstream": frame(1, bits=chunk("ABCD", b"none")),
        "sub-overrun": frame(1, bits=good[:4] + struct.pack("<I", sub_size + 40) + good[8:]),
        "header-bad": frame(1, bits=chunk("VP8L", b"\x00" + payload(riff(good), "VP8L")[1:])),
        "size-differs": frame(1, width=aw - 2, bits=good),
    }
    # Owner ruling 2026-12-06: an ANMF holding no bitstream is dropped, one whose sides differ decodes at the
    # bitstream's size.
    for name, broken in defects.items():
        data = animated([frame(0), broken, frame(2)])
        if name == "no-bitstream":
            add(case(f"r17-o-{name}", data, "decode", 2, 3, (anim3[0], anim3[2])))
        elif name == "size-differs":
            add(case(f"r17-o-{name}", data, "decode", 3, 3, anim3))
        else:
            add(case(f"r17-o-{name}", data, "refuse"))

    # (p) size limits: a VP8L side of 16,384 and an animation canvas side of 16,384.
    # cwebp's PNM reader refuses a side above 16,383, so this one is written by hand: no transform, no colour cache,
    # no meta codes, and five simple codes of one symbol each (green 0x80, red 0x40, blue 0x20, alpha 0xFF, distance
    # 0), so every pixel costs zero bits.
    single = [(1, 1), (0, 1), (1, 1)]
    wide_vp8l = vp8l_header(16384, 1, alpha=False) + vp8l_bits(
        [(0, 1), (0, 1), (0, 1)] + single + [(0x80, 8)] + single + [(0x40, 8)] + single + [(0x20, 8)] + single
        + [(0xFF, 8)] + [(1, 1), (0, 1), (0, 1), (0, 1)])
    add(case("r17-p-vp8l-16384", riff(chunk("VP8L", wide_vp8l)), "decode"))
    add(case("r17-p-canvas-16384", animated([frame(k) for k in range(3)], canvas=(16384, 1 + ah)), "decode", 3, 3,
             anim3))
    add(case("r17-p-canvas-16383", animated([frame(k) for k in range(3)], canvas=(16383, ah)), "decode", 3, 3, anim3))
    return out


# ---- The matrix groups of conformance/webp -------------------------------------------------------------------------

# Too large for the corpus's byte cap (three 16,384-wide RGBA16 canvases each); the record holds libwebp's answer and
# the decoder's limits tests cover the canvas sides.
PROBES_NOT_IN_CORPUS = ("r17-p-canvas-16383", "r17-p-canvas-16384")
LOSSLESS_FEATURES = {"predictor": "PREDICTION", "crosscolor": "CROSS-COLOR-TRANSFORM", "subgreen": "SUBTRACT-GREEN",
                     "palette": "PALETTE"}


def noise_table(seed, size=64):
    r = random.Random(seed)
    return [[r.randrange(256) for _ in range(size)] for _ in range(size)]


NOISE = noise_table(7)


def photo(x, y):
    """Smooth gradients with mild noise, so quality and method change the lossy output."""
    n = NOISE[y % 64][x % 64]
    return (((x * 6 + y * 2) + n // 16) & 255, ((x * 2 + y * 5) + n // 12) & 255, ((x * y) // 8 + 40 + n // 20) & 255,
            255)


def photo_alpha(x, y):
    r, g, b, _ = photo(x, y)
    return (r, g, b, (x * 9 + y * 4) & 255)


def smooth(x, y):
    return ((x * 4 + y * 2) & 255, (x * 3 + y * 5) & 255, (x * 2 + y * 4) & 255, 255)


def grey(x, y):
    v = x * 5 + y * 3
    return (v & 255, (v + 1) & 255, (v + 2) & 255, 255)


def palette_of(count, seed):
    r = random.Random(seed)
    colours = [(r.randrange(256), r.randrange(256), r.randrange(256), 255) for _ in range(count)]
    order = random.Random(seed + 1)
    picks = [[order.randrange(count) for _ in range(64)] for _ in range(64)]
    return lambda x, y: colours[picks[y][x]]


def scattered(count, band, seed):
    """band rows of a gradient (more than 256 colours, so no palette), then count colours scattered at random: the
    colour cache size cwebp picks depends on count."""
    r = random.Random(seed)
    colours = [(r.randrange(256), r.randrange(256), r.randrange(256)) for _ in range(count)]
    picks = [[r.randrange(count) for _ in range(64)] for _ in range(64)]

    def pixel(x, y):
        return (x * 4, y * 4, (x + y) * 2 & 255, 255) if y < band else (*colours[picks[y][x]], 255)
    return pixel


def random_colours(count, seed):
    r = random.Random(seed)
    colours = [(r.randrange(256), r.randrange(256), r.randrange(256)) for _ in range(count)]
    picks = [[r.randrange(count) for _ in range(64)] for _ in range(64)]
    return lambda x, y: (*colours[picks[y][x]], 255)


def alpha_filter(plane, width, height, kind):
    """libwebp's forward alpha filters (utils/filters_utils, dsp/filters.c): row 0 predicts from the left (its first
    pixel from 0); a later row's first pixel predicts from above; none, horizontal (left), vertical (above) or
    gradient (left + above - above-left, clipped) for the rest."""
    out = bytearray(len(plane))
    for y in range(height):
        for x in range(width):
            at = y * width + x
            if kind == "none":
                pred = 0
            elif y == 0:
                pred = plane[at - 1] if x else 0
            elif x == 0:
                pred = plane[at - width]
            elif kind == "h":
                pred = plane[at - 1]
            elif kind == "v":
                pred = plane[at - width]
            else:
                pred = min(255, max(0, plane[at - 1] + plane[at - width] - plane[at - width - 1]))
            out[at] = (plane[at] - pred) & 255
    return bytes(out)


ALPH_FILTERS = {"none": 0, "h": 1, "v": 2, "grad": 3}


def alph_chunk(tools, name, alpha_pixel, width, height, compression, kind):
    """An ALPH chunk written here, so its filter is the one named: method 0 stores the filtered plane; method 1 is the
    VP8L stream cwebp -lossless writes for an image whose green channel is that plane, less its 5-byte header."""
    plane = bytes(alpha_pixel(x, y) for y in range(height) for x in range(width))
    filtered = alpha_filter(plane, width, height, kind)
    header = bytes([compression | ALPH_FILTERS[kind] << 2])
    if compression == 0:
        return chunk("ALPH", header + filtered)
    source = tools.source(f"alph-green-{name}", width, height, lambda x, y: (0, filtered[y * width + x], 0, 255))
    stream = payload(tools.cwebp(f"alph-green-{name}", source, "-lossless", "-z", "6", "-exact"), "VP8L")
    return chunk("ALPH", header + stream[5:])


def tiff_exif(orientation=1):
    """A little-endian TIFF header with one IFD entry: Orientation (0x0112, SHORT, 1)."""
    return (b"II*\0" + struct.pack("<I", 8) + struct.pack("<H", 1) + struct.pack("<HHIHH", 0x0112, 3, 1, orientation, 0)
            + struct.pack("<I", 0))


def anim_truth(data):
    """The frame count, loop count and durations a file written by img2webp holds."""
    found = chunks_of(data)
    loop = struct.unpack("<H", next(p for f, p in found if f == "ANIM")[4:6])[0]
    durations = [int.from_bytes(p[12:15], "little") for f, p in found if f == "ANMF"]
    return len(durations), loop, durations


def matrix(tools):
    w, h = STILL_SIZE
    out = []
    add = out.append
    photo_src = tools.source("photo", w, h, photo)
    photo_alpha_src = tools.source("photo-alpha", w, h, photo_alpha)

    # Lossy VP8 stills.
    for q in (0, 50, 100):
        for m in range(7):
            data = tools.cwebp(f"lossy-q{q}-m{m}", photo_src, "-q", str(q), "-m", str(m))
            add(case(f"lossy-q{q}-m{m}", data, "decode"))
    for segments in range(1, 5):
        add(case(f"lossy-seg{segments}", tools.cwebp(f"lossy-seg{segments}", photo_src, "-segments", str(segments)),
                 "decode"))
    for kind, flag in (("simple", "-nostrong"), ("strong", "-strong")):
        for sharpness in range(8):
            cid = f"lossy-filter-{kind}-s{sharpness}"
            add(case(cid, tools.cwebp(cid, photo_src, flag, "-f", "60", "-sharpness", str(sharpness)), "decode"))
    for count in (1, 2, 4, 8):
        # 112 rows are 7 macroblock rows (row r goes to partition r mod count): 8 partitions leave the last empty.
        tall = tools.source("photo-tall", w, 64 + 48, photo)
        add(case(f"lossy-part{count}", tools.partitions(f"lossy-part{count}", tall, count), "decode"))

    # ALPH beside a lossy image: both compression methods with each filter, and quantized levels.
    vp8 = payload(tools.cwebp("alpha-base", photo_src, "-q", "75"), "VP8 ")
    for compression in (0, 1):
        for kind in ALPH_FILTERS:
            cid = f"alpha-c{compression}-f{kind}"
            alph = alph_chunk(tools, cid, lambda x, y: photo_alpha(x, y)[3], w, h, compression, kind)
            add(case(cid, riff(vp8x(ALPHA, w, h) + alph + chunk("VP8 ", vp8)), "decode"))
    add(case("alpha-levels", tools.cwebp("alpha-levels", photo_alpha_src, "-q", "75", "-alpha_q", "30"), "decode"))

    # Lossless VP8L: each transform, colour cache sizes and palette sizes, checked against cwebp's own report.
    def lossless(cid, pixel, size=64, cache=None, feature=None):
        source = tools.source(cid, size, size, pixel)
        data, report = tools.cwebp_verbose(cid, source, "-lossless", "-z", "6")
        if feature is not None and feature not in report:
            raise RuntimeError(f"{cid}: cwebp used no {feature}: {report.strip()}")
        chosen = re.search(r"cache=(\d+)", report)
        if cache is not None and (chosen is None or int(chosen.group(1)) != cache):
            raise RuntimeError(f"{cid}: cwebp chose another colour cache size than {cache}: {report.strip()}")
        add(case(cid, data, "decode"))

    lossless("lossless-predictor", smooth, feature=LOSSLESS_FEATURES["predictor"])
    lossless("lossless-crosscolor", smooth, feature=LOSSLESS_FEATURES["crosscolor"])
    lossless("lossless-subgreen", grey, feature=LOSSLESS_FEATURES["subgreen"])
    lossless("lossless-palette", palette_of(2, 21), feature=LOSSLESS_FEATURES["palette"])
    lossless("lossless-cache0", grey, cache=0)
    lossless("lossless-cache4", scattered(8, 5, 11), cache=4)
    lossless("lossless-cache10", random_colours(300, 3), cache=10)
    for count in (2, 4, 16, 256):
        lossless(f"lossless-pal{count}", palette_of(count, 30 + count), feature=LOSSLESS_FEATURES["palette"])

    # Sizes 1 to 17: lossy squares, and lossy with alpha at the complementary height.
    for n in range(1, 18):
        square = tools.source(f"size-{n}x{n}", n, n, photo)
        add(case(f"size-{n}x{n}", tools.cwebp(f"size-{n}x{n}", square, "-q", "75"), "decode"))
        if 18 - n != n:
            cid = f"size-{n}x{18 - n}"
            add(case(cid, tools.cwebp(cid, tools.source(cid, n, 18 - n, photo_alpha), "-q", "75"), "decode"))

    # The extended format around each kind of still bitstream.
    vp8l = payload(tools.cwebp("vp8x-lossless", photo_src, "-lossless", "-z", "6"), "VP8L")
    vp8l_alpha = payload(tools.cwebp("vp8x-lossless-alpha", photo_alpha_src, "-lossless", "-z", "6"), "VP8L")
    add(case("vp8x-lossy", riff(vp8x(0, w, h) + chunk("VP8 ", vp8)), "decode"))
    add(case("vp8x-lossless", riff(vp8x(0, w, h) + chunk("VP8L", vp8l)), "decode"))
    add(case("vp8x-lossless-alpha", riff(vp8x(ALPHA, w, h) + chunk("VP8L", vp8l_alpha)), "decode"))
    add(case("vp8x-lossy-alpha", tools.cwebp("vp8x-lossy-alpha", photo_alpha_src, "-q", "75"), "decode"))

    # Metadata chunks around a lossy image, in RFC 9649's order.
    icc, exif, xmp = b"icc-profile-bytes-" * 3, tiff_exif(), b"<x:xmpmeta xmlns:x='adobe:ns:meta/'/>"
    image = chunk("VP8 ", vp8)
    add(case("meta-icc", riff(vp8x(ICC, w, h) + chunk("ICCP", icc) + image), "decode"))
    add(case("meta-exif", riff(vp8x(EXIF, w, h) + image + chunk("EXIF", exif)), "decode"))
    add(case("meta-exif-prefix", riff(vp8x(EXIF, w, h) + image + chunk("EXIF", b"Exif\0\0" + exif)), "decode"))
    add(case("meta-xmp", riff(vp8x(XMP, w, h) + image + chunk("XMP ", xmp)), "decode"))
    add(case("meta-all", riff(vp8x(ICC | EXIF | XMP, w, h) + chunk("ICCP", icc) + image + chunk("EXIF", exif)
                              + chunk("XMP ", xmp)), "decode"))

    # Stills cut inside their bitstream: decoded incrementally, with the truncation warning.
    lossy_file = riff(chunk("VP8 ", vp8))
    lossless_file = riff(chunk("VP8L", vp8l))
    alpha_file = tools.cwebp("warn-alpha", photo_alpha_src, "-q", "75")
    for name, data in (("lossy", lossy_file), ("lossless", lossless_file), ("alpha", alpha_file)):
        add(case(f"warn-truncated-{name}", data[:len(data) * 3 // 5], "decode", warnings=[TRUNCATED],
                 incremental=True))

    # Animations: frame bitstreams from cwebp, framed here so every offset, flag and duration is the one named.
    aw, ah = ANIM_SIZE
    background = tools.source("anim-bg", aw, ah, photo)
    sprite = tools.source("anim-sprite", 12, 12, photo_alpha)
    sprite2 = tools.source("anim-sprite2", 10, 8, lambda x, y: photo_alpha(x + 5, y + 3))
    full = chunk("VP8L", payload(tools.cwebp("anim-bg", background, "-lossless", "-z", "6"), "VP8L"))
    lossy_sprite = tools.cwebp("anim-sprite-lossy", sprite, "-q", "75")
    lossy_sprite_chunks = chunk("ALPH", payload(lossy_sprite, "ALPH")) + chunk("VP8 ", payload(lossy_sprite, "VP8 "))
    lossless_sprite = chunk("VP8L", payload(tools.cwebp("anim-sprite2", sprite2, "-lossless", "-z", "6"), "VP8L"))
    durations = (50, 30, 80)

    def animation(frames, canvas=(aw, ah), loop=2):
        body = vp8x(ANIMATION | ALPHA, *canvas) + anim(loop) + b"".join(frames)
        return riff(body)

    for blend in (0, 1):
        for dispose in (0, 1):
            frames = [anmf(0, 0, aw, ah, durations[0], blend, dispose, full),
                      anmf(4, 6, 12, 12, durations[1], blend, dispose, lossy_sprite_chunks),
                      anmf(10, 14, 10, 8, durations[2], blend, dispose, lossless_sprite)]
            loop = 0 if blend == dispose == 0 else 2
            add(case(f"anim-blend{blend}-dispose{dispose}", animation(frames, loop=loop), "decode", 3, loop,
                     durations))
    edge = [anmf(0, 0, aw, ah, 40, True, False, full), anmf(aw - 10, ah - 8, 10, 8, 40, True, True, lossless_sprite),
            anmf(14, 0, 10, 8, 40, False, False, lossless_sprite)]
    add(case("anim-edge-corners", animation(edge), "decode", 3, 2, (40, 40, 40)))
    odd = tools.source("anim-odd", 9, 7, photo)
    odd_chunk = chunk("VP8L", payload(tools.cwebp("anim-odd", odd, "-lossless", "-z", "6"), "VP8L"))
    odd_frames = [anmf(0, 0, 9, 7, 20, True, False, odd_chunk), anmf(16, 16, 9, 7, 20, True, False, odd_chunk)]
    add(case("anim-edge-odd-canvas", animation(odd_frames, canvas=(25, 23), loop=1), "decode", 2, 1, (20, 20)))
    identical = [anmf(0, 0, aw, ah, 60, True, False, full), anmf(0, 0, aw, ah, 60, True, False, full),
                 anmf(4, 6, 12, 12, 60, True, False, lossy_sprite_chunks)]
    add(case("anim-identical", animation(identical, loop=5), "decode", 3, 5, (60, 60, 60)))
    keyframe_sources = [tools.source(f"key-{k}", aw, ah, frame_pixel(k)) for k in range(6)]
    keyframes = tools.img2webp("anim-keyframes", keyframe_sources, ["-lossy", "-q", "60", "-kmin", "2", "-kmax", "3"],
                               (30, 40, 50, 60, 70, 80), loop=4)
    count, loop, stored = anim_truth(keyframes)
    add(case("anim-keyframes", keyframes, "decode", count, loop, stored))
    return out


def anmf_raw(content):
    return chunk("ANMF", content)


def main(argv):
    parser = argparse.ArgumentParser(prog="webp_generate.py")
    parser.add_argument("--out", required=True)
    parser.add_argument("--probes", action="store_true")
    parser.add_argument("--tools")
    args = parser.parse_args(argv)
    tools_dir = args.tools or default_tools()
    os.makedirs(args.out, exist_ok=True)
    work = tempfile.mkdtemp(prefix="webp-generate-")
    try:
        tools = Tools(tools_dir, work)
        written = probes(tools)
        if not args.probes:
            written = [entry for entry in written if entry[0] not in PROBES_NOT_IN_CORPUS] + matrix(tools)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    for cid, data, _ in written:
        with open(os.path.join(args.out, f"{cid}.webp"), "wb") as f:
            f.write(data)
    cases = sorted((entry for _, _, entry in written), key=lambda entry: entry["id"])
    with open(os.path.join(args.out, "cases.json"), "w", encoding="utf-8") as f:
        json.dump(cases, f, indent=2)
        f.write("\n")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
