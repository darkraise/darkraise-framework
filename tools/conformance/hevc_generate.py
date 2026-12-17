#!/usr/bin/env python3
"""Generates the HEVC stream corpus conformance/hevc: intra streams HM's encoder writes from the repository's Kodak
images, each with its decoded picture hash SEI, and malformed and unsupported streams made from them.

    hevc_generate.py --out <dir>      write the corpus into <dir>, which must not exist
    hevc_generate.py --inputs         print the repository files the generator reads (the Kodak PNGs, in Git LFS)

The references are built first (hevc_build.py: HM-18.0 with the four patches source.json pins, and libde265's
dec265). Each case is encoded by TAppEncoder from a crop of a Kodak image (or a seeded pattern) converted to YUV,
then decoded by the patched TAppDecoder with its syntax trace and decision counts on. A case is kept only when HM
checks every picture against the stream's MD5 hash SEI and dec265's output equals HM's sample for sample.

A decode row records the parameter sets and slice segment headers as the trace reads them, each picture's hash SEI
and the MD5s of its cropped output planes (16-bit little-endian samples), and its tool use counts: patch 2's decision
counts with the tools the parameter sets switch on (tiles, wavefront, scaling lists, deblocking control, conformance
window, depths, layout, CTB size). A row whose case names trace tools carries "trace": N, the fewest CTUs whose trace
holds each of them; hevc_vectors.py syntax-trace keeps those CTUs.

A malformed or unsupported row is a decode case's stream with one header element rewritten (the element's bits
located from the trace, the RBSP rebuilt with its trailing bits and its emulation prevention redone), a stream cut
short, or a stream HM wrote with patch 3's --MalformedSliceData fault or with a range-extension format; it records
the element, its old and new values, and the exception type and stage the HEIC plan's D2 and D11 give."""

import argparse
import hashlib
import json
import os
import random
import re
import shutil
import subprocess
import sys
import tempfile
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, HERE)

import hevc_build  # noqa: E402

CORPUS = "hevc"
DEFAULT_ROOT = os.path.join(REPO, "tests", "assets", "verification", "conformance")
KODAK = os.path.join(REPO, "tests", "assets", "verification", "benchmark", "png", "images")
BYTE_CAP = 4 * 1024 * 1024
TIMEOUT_SECONDS = 600
MAX_TRACE_CTUS = 24
LICENCES = {
    "Kodak-unrestricted": "the Kodak Lossless True Color Image Suite, released by the Eastman Kodak Company for "
                          "unrestricted usage",
    "generated": "written by this generator from its own seeded patterns (the repository's licence)",
}
MALFORMED = "MalformedFileException"
UNSUPPORTED = "UnsupportedFormatException"


class CorpusError(Exception):
    pass


# -- Sources --------------------------------------------------------------------------------------------------------

def read_png(path):
    """(width, height, rows): an 8-bit RGB, non-interlaced PNG as one bytes object per row."""
    with open(path, "rb") as f:
        data = f.read()
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise CorpusError(f"{path} is not a PNG (an LFS pointer? git lfs pull)")
    pos, idat, header = 8, [], None
    while pos < len(data):
        length = int.from_bytes(data[pos:pos + 4], "big")
        kind = data[pos + 4:pos + 8]
        body = data[pos + 8:pos + 8 + length]
        if kind == b"IHDR":
            header = body
        elif kind == b"IDAT":
            idat.append(body)
        pos += 12 + length
    width, height = int.from_bytes(header[0:4], "big"), int.from_bytes(header[4:8], "big")
    if header[8:13] != bytes([8, 2, 0, 0, 0]):
        raise CorpusError(f"{path}: only 8-bit RGB non-interlaced PNGs are read")
    raw = zlib.decompress(b"".join(idat))
    stride, rows, previous = width * 3, [], bytearray(width * 3)
    for y in range(height):
        kind = raw[y * (stride + 1)]
        line = bytearray(raw[y * (stride + 1) + 1:(y + 1) * (stride + 1)])
        for i in range(stride):
            a = line[i - 3] if i >= 3 else 0
            b = previous[i]
            c = previous[i - 3] if i >= 3 else 0
            if kind == 1:
                line[i] = (line[i] + a) & 255
            elif kind == 2:
                line[i] = (line[i] + b) & 255
            elif kind == 3:
                line[i] = (line[i] + ((a + b) >> 1)) & 255
            elif kind == 4:
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                line[i] = (line[i] + (a if pa <= pb and pa <= pc else b if pb <= pc else c)) & 255
        rows.append(bytes(line))
        previous = line
    return width, height, rows


_PNG_CACHE = {}


def kodak_rgb(name, x, y, width, height):
    if name not in _PNG_CACHE:
        _PNG_CACHE[name] = read_png(os.path.join(KODAK, f"{name}.png"))
    full_width, full_height, rows = _PNG_CACHE[name]
    if x + width > full_width or y + height > full_height:
        raise CorpusError(f"{name}: the crop {x},{y} {width}x{height} leaves the {full_width}x{full_height} image")
    return [rows[y + j][x * 3:(x + width) * 3] for j in range(height)]


def pattern_rgb(kind, seed, width, height):
    """Seeded synthetic content: "noise" (independent samples) or "glyphs" (two-colour 4x4 cells on a flat ground,
    the screen content transform skip wins on)."""
    rng = random.Random(seed)
    if kind == "noise":
        return [bytes(rng.randrange(256) for _ in range(width * 3)) for _ in range(height)]
    if kind == "glyphs":
        cells = {}
        rows = []
        for j in range(height):
            line = bytearray()
            for i in range(width):
                cell = (i // 4, j // 4)
                if cell not in cells:
                    cells[cell] = (rng.getrandbits(16), rng.choice([(20, 20, 20), (235, 235, 235), (200, 30, 40)]))
                bits, ink = cells[cell]
                on = (bits >> ((j % 4) * 4 + i % 4)) & 1
                line += bytes(ink) if on else bytes((128, 160, 96))
            rows.append(bytes(line))
        return rows
    raise CorpusError(f"unknown pattern {kind}")


def source_rgb(source, width, height):
    if source[0] == "kodak":
        _, name, x, y = source
        return kodak_rgb(name, x, y, width, height)
    if source[0] == "pattern":
        return pattern_rgb(source[1], source[2], width, height)
    if source[0] == "split":
        # Left half from a Kodak crop, right half from a pattern.
        _, kodak, pattern = source
        half = width // 2
        left = source_rgb(kodak, half, height)
        right = source_rgb(pattern, width - half, height)
        return [left[j] + right[j] for j in range(height)]
    raise CorpusError(f"unknown source {source!r}")


def _clip(value, depth):
    return 0 if value < 0 else min(value, (1 << depth) - 1)


def _scaled(numerator, denominator):
    """numerator / denominator rounded half away from zero, in integers."""
    half = denominator // 2
    return (numerator + half) // denominator if numerator >= 0 else -((-numerator + half) // denominator)


def yuv_file(rgb, width, height, layout, depth_luma, depth_chroma):
    """The raw YUV file HM reads: BT.601 limited-range planes (Kr 0.299, Kb 0.114) computed exactly in integers at
    each depth, subsampled chroma from the mean of each block it covers; every sample two bytes little-endian when
    either depth is above 8."""
    wide = max(depth_luma, depth_chroma) > 8
    planes = []
    luma = []
    shift = depth_luma - 8
    for j in range(height):
        row = rgb[j]
        for i in range(width):
            r, g, b = row[3 * i], row[3 * i + 1], row[3 * i + 2]
            value = (16 << shift) + _scaled((219 << shift) * (299 * r + 587 * g + 114 * b), 255 * 1000)
            luma.append(_clip(value, depth_luma))
    planes.append(luma)
    if layout != "400":
        shift = depth_chroma - 8
        sub_x, sub_y = {"420": (2, 2), "422": (2, 1), "444": (1, 1)}[layout]
        count = sub_x * sub_y
        cb, cr = [], []
        for j in range(0, height, sub_y):
            for i in range(0, width, sub_x):
                r = g = b = 0
                for dj in range(sub_y):
                    row = rgb[j + dj]
                    for di in range(sub_x):
                        r += row[3 * (i + di)]
                        g += row[3 * (i + di) + 1]
                        b += row[3 * (i + di) + 2]
                # Cb = 224 (B - Y') / 1.772 / 255 and Cr = 224 (R - Y') / 1.402 / 255 over the block's samples.
                blue = 1000 * b - (299 * r + 587 * g + 114 * b)
                red = 1000 * r - (299 * r + 587 * g + 114 * b)
                cb.append(_clip((128 << shift) + _scaled((224 << shift) * blue * 1000, count * 255 * 1000 * 1772),
                                depth_chroma))
                cr.append(_clip((128 << shift) + _scaled((224 << shift) * red * 1000, count * 255 * 1000 * 1402),
                                depth_chroma))
        planes += [cb, cr]
    out = bytearray()
    for plane in planes:
        if wide:
            for value in plane:
                out += value.to_bytes(2, "little")
        else:
            out += bytes(plane)
    return bytes(out)


# -- Annex B streams and the trace ----------------------------------------------------------------------------------

SECTION = re.compile(r"^=+ (.+?) =+$")
ELEMENT = re.compile(r"^\s*\d+\s+(\S+)\s+(u\((\d+)\)|ue\(v\)|se\(v\))\s*:\s*(-?\d+)\s*$")
NAL_SECTIONS = {"Video Parameter Set": "vps", "Sequence Parameter Set": "sps", "Picture Parameter Set": "pps",
                "Slice": "slice", "SEI message": "sei"}
TRAILING = ("rbsp_stop_one_bit", "rbsp_alignment_zero_bit")


def nal_kind(nal_type):
    if nal_type <= 31:
        return "slice"
    return {32: "vps", 33: "sps", 34: "pps", 35: "aud", 36: "eos", 37: "eob", 38: "fd", 39: "sei", 40: "sei"}.get(
        nal_type, "other")


def split_annexb(data):
    """[(start code length, NAL bytes)] of an Annex B byte stream."""
    starts = []
    i = 0
    while i + 3 <= len(data):
        if data[i] == 0 and data[i + 1] == 0 and data[i + 2] == 1:
            length = 4 if i > 0 and data[i - 1] == 0 else 3
            starts.append((i + 3, length))
            i += 3
        else:
            i += 1
    if not starts or starts[0][0] - starts[0][1] != 0:
        raise CorpusError("the stream does not start with a start code")
    units = []
    for n, (begin, length) in enumerate(starts):
        end = starts[n + 1][0] - starts[n + 1][1] if n + 1 < len(starts) else len(data)
        units.append((length, data[begin:end]))
    return units


def unescape(payload):
    out = bytearray()
    zeros = 0
    for byte in payload:
        if zeros >= 2 and byte == 3:
            zeros = 0
            continue
        out.append(byte)
        zeros = zeros + 1 if byte == 0 else 0
    return bytes(out)


def escape(rbsp):
    out = bytearray()
    zeros = 0
    for byte in rbsp:
        if zeros >= 2 and byte <= 3:
            out.append(3)
            zeros = 0
        out.append(byte)
        zeros = zeros + 1 if byte == 0 else 0
    if out and out[-1] == 0:
        out.append(3)
    return bytes(out)


def ue_bits(value):
    code = bin(value + 1)[2:]
    return "0" * (len(code) - 1) + code


def code_bits(descriptor, value):
    if descriptor == "ue(v)":
        if value < 0:
            raise CorpusError(f"ue(v) cannot hold {value}")
        return ue_bits(value)
    if descriptor == "se(v)":
        return ue_bits(2 * value - 1 if value > 0 else -2 * value)
    width = int(descriptor[2:-1])
    if not 0 <= value < (1 << width):
        raise CorpusError(f"{descriptor} cannot hold {value}")
    return format(value, f"0{width}b") if width else ""


def to_bits(data):
    return "".join(format(byte, "08b") for byte in data)


def from_bits(bits):
    if len(bits) % 8:
        raise CorpusError("a bit string that is not whole bytes")
    return bytes(int(bits[i:i + 8], 2) for i in range(0, len(bits), 8))


def parse_trace_sections(text):
    """[(kind, [(name, descriptor, value)])]: the trace's header sections in order, a sub-section (the hash SEI's
    payload) joined to the section before it."""
    sections = []
    for line in text.splitlines():
        if line.startswith("@"):
            continue
        match = SECTION.match(line.strip())
        if match:
            kind = NAL_SECTIONS.get(match.group(1).strip())
            if kind:
                sections.append((kind, []))
            elif not sections:
                raise CorpusError(f"a trace sub-section before any section: {line.strip()}")
            continue
        match = ELEMENT.match(line)
        if match and sections:
            sections[-1][1].append((match.group(1), match.group(2), int(match.group(4))))
    return sections


class Nal:
    def __init__(self, start, payload):
        self.start = start
        self.header = payload[:2]
        self.type = (payload[0] >> 1) & 63
        self.kind = nal_kind(self.type)
        self.rbsp = unescape(payload[2:])
        self.elements = []  # (name, descriptor, value, bit offset, bit length)
        self.header_bits = None  # a slice segment's header length in bits, byte alignment excluded


class Stream:
    """An Annex B stream whose header elements are located from the patched HM's trace."""

    def __init__(self, data, trace_text):
        self.data = data
        self.nals = [Nal(start, payload) for start, payload in split_annexb(data)]
        sections = parse_trace_sections(trace_text)
        cursor = 0
        for nal in self.nals:
            if nal.kind not in ("vps", "sps", "pps", "slice", "sei"):
                continue
            total = 8 * len(nal.rbsp)
            offset = 0
            while True:
                if cursor >= len(sections) or sections[cursor][0] != nal.kind:
                    got = sections[cursor][0] if cursor < len(sections) else "the end of the trace"
                    raise CorpusError(f"NAL unit type {nal.type} meets trace section {got}")
                for name, descriptor, value in sections[cursor][1]:
                    length = len(code_bits(descriptor, value))
                    nal.elements.append((name, descriptor, value, offset, length))
                    offset += length
                cursor += 1
                if nal.kind != "sei" or offset >= total:
                    break
            if nal.kind == "slice":
                nal.header_bits = offset
                tail = to_bits(nal.rbsp)[offset:offset + 8 - offset % 8]
                if not tail.startswith("1") or "1" in tail[1:]:
                    raise CorpusError("a slice segment header not followed by its byte alignment")
            elif offset != total:
                raise CorpusError(f"the trace of a {nal.kind} NAL unit spans {offset} bits, its RBSP {total}")
            check = "".join(code_bits(d, v) for _, d, v, _, _ in nal.elements)
            if to_bits(nal.rbsp)[:offset] != check:
                raise CorpusError(f"a {nal.kind} NAL unit's bits differ from the values its trace gives")
        if cursor != len(sections):
            raise CorpusError(f"the trace holds {len(sections) - cursor} sections no NAL unit took")
        if self.serialize() != data:
            raise CorpusError("the stream does not survive unescaping and escaping again")

    def of_kind(self, kind):
        return [n for n, nal in enumerate(self.nals) if nal.kind == kind]

    def find(self, kind, name, unit=0, occurrence=0):
        """(NAL index, element index) of the occurrence-th element named name in the unit-th NAL unit of a kind."""
        index = self.of_kind(kind)[unit]
        hits = [k for k, element in enumerate(self.nals[index].elements) if element[0] == name]
        if len(hits) <= occurrence:
            raise CorpusError(f"no {name} #{occurrence} in {kind} #{unit}")
        return index, hits[occurrence]

    def value(self, kind, name, unit=0, occurrence=0):
        index, element = self.find(kind, name, unit, occurrence)
        return self.nals[index].elements[element][2]

    def edit(self, edits):
        """The stream's bytes with header elements' bits replaced. Each edit is {kind, name, unit, occurrence} and
        either value (coded with the element's descriptor) or bits (a bit string, so flags can be inserted); a NAL
        unit's RBSP is rebuilt with its trailing bits (a slice segment: its byte alignment, then its slice data
        unchanged) and escaped again."""
        changes = {}
        for e in edits:
            index, element = self.find(e["kind"], e["name"], e.get("unit", 0), e.get("occurrence", 0))
            descriptor = self.nals[index].elements[element][1]
            bits = e["bits"] if "bits" in e else code_bits(descriptor, e["value"])
            changes.setdefault(index, []).append((element, bits))
        replace = {}
        for index, items in changes.items():
            nal = self.nals[index]
            bits_all = to_bits(nal.rbsp)
            body = bits_all[:nal.header_bits if nal.kind == "slice" else bits_all.rindex("1")]
            for element, new in sorted(items, reverse=True):
                _, _, _, offset, length = nal.elements[element]
                body = body[:offset] + new + body[offset + length:]
            rbsp = from_bits(body + "1" + "0" * (-(len(body) + 1) % 8))
            if nal.kind == "slice":
                rbsp += nal.rbsp[(nal.header_bits + 8) // 8:]
            replace[index] = nal.header + escape(rbsp)
        return self.serialize(replace)

    def serialize(self, replace=None, drop=()):
        replace = replace or {}
        out = bytearray()
        for n, nal in enumerate(self.nals):
            if n in drop:
                continue
            out += b"\x00" * (nal.start - 3) + b"\x00\x00\x01"
            out += replace.get(n, nal.header + escape(nal.rbsp))
        return bytes(out)

    def headers(self):
        """The parameter sets and slice segment headers as dicts of element values (a repeated name as a list)."""
        record = {"vps": [], "sps": [], "pps": [], "slices": []}
        for nal in self.nals:
            if nal.kind not in ("vps", "sps", "pps", "slice"):
                continue
            values = {}
            for name, _, value, _, _ in nal.elements:
                if name not in TRAILING:
                    values.setdefault(name, []).append(value)
            record["slices" if nal.kind == "slice" else nal.kind].append(
                {name: v[0] if len(v) == 1 else v for name, v in values.items()})
        return record


# -- Running the references -----------------------------------------------------------------------------------------

CONFIGS = {"main": "encoder_intra_main.cfg", "main10": "encoder_intra_main10.cfg", "rext": "encoder_intra_main_rext.cfg"}
POC_LINE = re.compile(r"^POC\s+(-?\d+)\b.*\[MD5:([^\]]*)\]")
COUNT_USES = {"intra_nxn_cus": "intra-nxn", "pcm_cus": "pcm", "bypass_cus": "bypass",
              "transform_skip_blocks": "transform-skip", "coded_blocks": "coded-blocks", "signs_hidden": "sign-hiding",
              "cu_qp_deltas": "cu-qp-delta", "sao_band_ctbs": "sao-band", "sao_edge_ctbs": "sao-edge",
              "deblocked_edges": "deblocking", "strong_filtered_edges": "strong-filter",
              "chroma_deblocked_edges": "chroma-deblocking", "strong_intra_smoothed": "strong-intra-smoothing",
              "dependent_slice_segments": "dependent-slices", "entry_points": "entry-points", "ctus": "ctus",
              "cus": "cus"}


def run(args, env=None, check=True):
    result = subprocess.run([str(a) for a in args], env=env, capture_output=True, text=True, timeout=TIMEOUT_SECONDS)
    if check and result.returncode != 0:
        raise CorpusError(f"{os.path.basename(str(args[0]))} exited {result.returncode}: "
                          f"{(result.stdout + result.stderr).strip()[-600:]}")
    return result


class Tools:
    def __init__(self, pins):
        problems = hevc_build.check(pins)
        if problems:
            raise CorpusError("; ".join(problems) + " (run python3 tools/conformance/hevc_build.py)")
        self.pins = pins
        self.encoder = hevc_build.tool_path("TAppEncoder", pins)
        self.decoder = hevc_build.tool_path("TAppDecoder", pins)
        self.dec265 = hevc_build.tool_path("dec265", pins)
        self.cfg = os.path.join(hevc_build.source_dir("HM", pins), "cfg")

    def encode(self, case, work):
        """The stream TAppEncoder writes for a case."""
        width, height = case["size"]
        depth_luma, depth_chroma = case["depth"]
        input_luma, input_chroma = case["inputDepth"]
        rgb = source_rgb(case["source"], width, height)
        yuv = os.path.join(work, "in.yuv")
        with open(yuv, "wb") as f:
            f.write(yuv_file(rgb, width, height, case["layout"], input_luma, input_chroma))
        stream = os.path.join(work, "enc.hevc")
        options = list(case["options"])
        if case.get("scalingList"):
            path = os.path.join(work, "scaling.txt")
            with open(path, "w", encoding="ascii") as f:
                f.write(scaling_list_file(case["scalingList"]))
            options += ["--ScalingList=2", f"--ScalingListFile={path}"]
        run([self.encoder, "-c", os.path.join(self.cfg, CONFIGS[case["config"]]), "-i", yuv, "-wdt", width,
             "-hgt", height, "-fr", 1, "-f", 1, "-q", case["qp"], f"--InputBitDepth={input_luma}",
             f"--InputBitDepthC={input_chroma}", f"--MSBExtendedBitDepth={input_luma}",
             f"--MSBExtendedBitDepthC={input_chroma}", f"--InternalBitDepth={depth_luma}",
             f"--InternalBitDepthC={depth_chroma}", f"--InputChromaFormat={case['layout']}",
             f"--ChromaFormatIDC={case['layout']}", "--SEIDecodedPictureHash=1", *options, "-b", stream,
             "-o", "/dev/null"])
        with open(stream, "rb") as f:
            data = f.read()
        if not data:
            raise CorpusError("TAppEncoder wrote an empty stream (its input file is shorter than one picture?)")
        return data

    def hashes(self, data, work, env=None):
        """Each picture's POC and hash SEI MD5s, after HM checked them, and HM's output; the stream at work/case.hevc."""
        path = os.path.join(work, "case.hevc")
        with open(path, "wb") as f:
            f.write(data)
        out = os.path.join(work, "hm.yuv")
        result = run([self.decoder, "-b", path, "-o", out, "-d", 0], env=env)
        hashes = []
        for line in result.stdout.splitlines():
            match = POC_LINE.match(line.strip())
            if match:
                fields = match.group(2).split(",")
                if fields[-1] != "(OK)":
                    raise CorpusError(f"HM's hash check failed: {line.strip()}")
                hashes.append({"poc": int(match.group(1)), "md5": fields[:-1]})
        if not hashes:
            raise CorpusError(f"HM decoded no picture with a hash: {result.stdout.strip()[-400:]}")
        return hashes, path, out

    def decode(self, data, work):
        """HM's decode of a stream: {stream, trace, counts, pictures}, after HM's hash check and dec265's agreement."""
        trace, counts = (os.path.join(work, name) for name in ("trace.txt", "counts.jsonl"))
        for name in (trace, counts):
            if os.path.exists(name):
                os.remove(name)
        env = dict(os.environ, DARKRAISE_HM_TRACE=trace, DARKRAISE_HM_COUNTS=counts)
        hashes, path, out = self.hashes(data, work, env)
        with open(trace, encoding="utf-8") as f:
            trace_text = f.read()
        with open(counts, encoding="utf-8") as f:
            counted = [json.loads(line) for line in f if line.strip()]
        stream = Stream(data, trace_text)
        headers = stream.headers()
        planes = output_planes(headers["sps"][0])
        with open(out, "rb") as f:
            hm = split_output(f.read(), planes, per_plane=False, pictures=len(hashes))
        out265 = os.path.join(work, "dec265.yuv")
        run([self.dec265, "-q", "-c", "-t", 0, "-o", out265, path])
        with open(out265, "rb") as f:
            de265 = split_output(f.read(), planes, per_plane=True, pictures=len(hashes))
        if hm != de265:
            raise CorpusError("dec265's output differs from HM's")
        pictures = []
        for picture, (hashed, decoded) in enumerate(zip(hashes, hm)):
            sps = headers["sps"][0]
            pictures.append({
                "poc": hashed["poc"], "width": sps["pic_width_in_luma_samples"],
                "height": sps["pic_height_in_luma_samples"], "layout": LAYOUTS[sps["chroma_format_idc"]],
                "depth": [8 + sps["bit_depth_luma_minus8"], 8 + sps["bit_depth_chroma_minus8"]],
                "hash": {"type": "md5", **dict(zip(("y", "u", "v"), hashed["md5"]))},
                "output": dict({"width": planes[0][0], "height": planes[0][1]},
                               **{name: hashlib.md5(plane).hexdigest() for name, plane in zip("yuv", decoded)})})
        return {"stream": stream, "headers": headers, "trace": trace_text, "counts": counted, "pictures": pictures}


LAYOUTS = {0: "400", 1: "420", 2: "422", 3: "444"}


def output_planes(sps):
    """[(width, height, depth)] of each output plane: the picture cropped by its conformance window."""
    layout = sps["chroma_format_idc"]
    sub_x, sub_y = {0: (1, 1), 1: (2, 2), 2: (2, 1), 3: (1, 1)}[layout]
    width, height = sps["pic_width_in_luma_samples"], sps["pic_height_in_luma_samples"]
    if sps["conformance_window_flag"]:
        width -= sub_x * (sps["conf_win_left_offset"] + sps["conf_win_right_offset"])
        height -= sub_y * (sps["conf_win_top_offset"] + sps["conf_win_bottom_offset"])
    luma, chroma = 8 + sps["bit_depth_luma_minus8"], 8 + sps["bit_depth_chroma_minus8"]
    planes = [(width, height, luma)]
    if layout:
        planes += [(width // sub_x, height // sub_y, chroma)] * 2
    return planes


def split_output(data, planes, per_plane, pictures):
    """Each picture's planes as 16-bit little-endian samples. HM writes every sample in two bytes when any plane's
    depth is above 8; dec265 decides per plane."""
    wide_all = max(depth for _, _, depth in planes) > 8
    out, pos = [], 0
    for _ in range(pictures):
        picture = []
        for width, height, depth in planes:
            size = 2 if (depth > 8 if per_plane else wide_all) else 1
            raw = data[pos:pos + width * height * size]
            if len(raw) != width * height * size:
                raise CorpusError("a decoder's output is shorter than its pictures")
            pos += len(raw)
            picture.append(raw if size == 2 else b"".join(bytes((v, 0)) for v in raw))
        out.append(picture)
    if pos != len(data):
        raise CorpusError(f"a decoder wrote {len(data) - pos} bytes beyond its pictures' planes")
    return out


def uses_of(analysis):
    """The tool use counts of a decoded stream: patch 2's counts summed over its pictures, and the tools its
    parameter sets and slice segment headers switch on."""
    uses = {}

    def add(name, count=1):
        if count:
            uses[name] = uses.get(name, 0) + count

    for picture in analysis["counts"]:
        for key, name in COUNT_USES.items():
            add(name, picture[key])
        slices = picture["slice_segments"] - picture["dependent_slice_segments"]
        add("slices", slices if slices > 1 else 0)
    headers = analysis["headers"]
    for sps in headers["sps"]:
        add(f"layout-{LAYOUTS[sps['chroma_format_idc']]}")
        add(f"depth-luma-{8 + sps['bit_depth_luma_minus8']}")
        if sps["chroma_format_idc"]:
            add(f"depth-chroma-{8 + sps['bit_depth_chroma_minus8']}")
            if sps["bit_depth_luma_minus8"] != sps["bit_depth_chroma_minus8"]:
                add("depth-mixed")
        add(f"ctb-{1 << (3 + sps['log2_min_luma_coding_block_size_minus3'] + sps['log2_diff_max_min_luma_coding_block_size'])}")
        add("conformance-window", sps["conformance_window_flag"])
        if sps["pcm_enabled_flag"]:
            add("pcm-loop-filter-disabled", sps["pcm_loop_filter_disable_flag"])
        if sps["scaling_list_enabled_flag"]:
            explicit = sps.get("sps_scaling_list_data_present_flag", 0) or any(
                pps.get("pps_scaling_list_data_present_flag", 0) for pps in headers["pps"])
            add("scaling-list-explicit" if explicit else "scaling-list-default")
            for holder in [sps, *headers["pps"]]:
                deltas = holder.get("scaling_list_pred_matrix_id_delta", [])
                add("scaling-list-prediction", sum(1 for d in (deltas if isinstance(deltas, list) else [deltas]) if d))
    for pps in headers["pps"]:
        if pps["tiles_enabled_flag"]:
            add("tiles", (pps["num_tile_columns_minus1"] + 1) * (pps["num_tile_rows_minus1"] + 1))
            add("tiles-explicit", 1 - pps["uniform_spacing_flag"])
            add("loop-filter-across-tiles-off", 1 - pps["loop_filter_across_tiles_enabled_flag"])
        add("wavefront", pps["entropy_coding_sync_enabled_flag"])
        add("chroma-qp-offset-pps", int(bool(pps["pps_cb_qp_offset"] or pps["pps_cr_qp_offset"])))
        if pps["deblocking_filter_control_present_flag"]:
            add("deblocking-pps-offsets", int(bool(pps.get("pps_beta_offset_div2") or pps.get("pps_tc_offset_div2"))))
            add("deblocking-disabled-pps", pps.get("pps_deblocking_filter_disabled_flag", 0))
    across = headers["pps"][0]["pps_loop_filter_across_slices_enabled_flag"]
    for header in headers["slices"]:
        add("deblocking-slice-override", header.get("deblocking_filter_override_flag", 0))
        add("deblocking-disabled-slice", header.get("slice_deblocking_filter_disabled_flag", 0))
        add("chroma-qp-offset-slice", int(bool(header.get("slice_cb_qp_offset") or header.get("slice_cr_qp_offset"))))
        if not header.get("dependent_slice_segment_flag") and header.get("slice_segment_address"):
            add("loop-filter-across-slices-off", 1 - header.get("slice_loop_filter_across_slices_enabled_flag", across))
    return dict(sorted(uses.items()))


def scaling_list_file(seed):
    """An HM scaling list file: seeded matrices, some equal to an earlier list of the same size (coded as a
    reference to it) and some with large steps (coded with large deltas)."""
    rng = random.Random(seed)
    names = [["INTRA4X4_LUMA", "INTRA4X4_CHROMAU", "INTRA4X4_CHROMAV", "INTER4X4_LUMA", "INTER4X4_CHROMAU",
              "INTER4X4_CHROMAV"]]
    for size in ("8X8", "16X16", "32X32"):
        names.append([f"{mode}{size}_{plane}" for mode in ("INTRA", "INTER") for plane in ("LUMA", "CHROMAU", "CHROMAV")])
    lines = []
    for size_id, row in enumerate(names):
        count = 16 if size_id == 0 else 64
        lists = []
        for list_id, name in enumerate(row):
            if size_id == 3 and list_id % 3:
                continue
            if list_id in (2, 4) and lists:
                values = list(lists[-1][0])
                dc = lists[-1][1]
            else:
                values = [rng.choice((rng.randrange(8, 40), rng.randrange(120, 250))) for _ in range(count)]
                dc = rng.randrange(8, 64)
            lists.append((values, dc))
            lines.append(f"{name} =")
            lines.append(",".join(str(v) for v in values) + ",")
            if size_id >= 2:
                lines.append(f"{name}_DC =")
                lines.append(f"{dc},")
    return "\n".join(lines) + "\n"


# -- Cases ----------------------------------------------------------------------------------------------------------

UNFILTERED = ["--LoopFilterDisable=1", "--SAO=0"]
PCM = ["--PCMEnabledFlag=1", "--PCMLog2MinSize=3", "--PCMLog2MaxSize=5"]
BYPASS = ["--TransquantBypassEnable=1", "--CUTransquantBypassFlagForce=1"]
QP_DELTA = ["--MaxCuDQPDepth=2", "--AdaptiveQP=1", "--MaxQPAdaptationRange=6"]
# The range-extension configuration with every range-extension tool off, so only the format leaves Main 10.
REXT_OFF = ["--ExtendedPrecision=0", "--ImplicitResidualDPCM=0", "--ExplicitResidualDPCM=0", "--ResidualRotation=0",
            "--SingleSignificanceMapContext=0", "--GolombRiceParameterAdaptation=0",
            "--HighPrecisionPredictionWeighting=0", "--CrossComponentPrediction=0", "--IntraReferenceSmoothing=1",
            "--TransformSkipLog2MaxSize=2"]
CTB32 = ["--MaxCUSize=32", "--MaxPartitionDepth=3"]
CTB16 = ["--MaxCUSize=16", "--MaxPartitionDepth=2", "--QuadtreeTULog2MaxSize=4"]
NOISE = ("pattern", "noise", 1)
GLYPHS = ("pattern", "glyphs", 2)


def kodak(name, x, y):
    return ("kodak", name, x, y)


def case(case_id, group, source, size, options=(), *, config="main", depth=(8, 8), layout="420", qp=27,
         classes=(), trace=(), scaling=None, input_depth=None):
    return {"id": case_id, "group": group, "source": source, "size": size, "options": list(options),
            "config": config, "depth": depth, "inputDepth": input_depth or depth, "layout": layout, "qp": qp,
            "classes": list(classes), "trace": list(trace), "scalingList": scaling}


# Streams that decode, by group: "unfiltered" (deblocking and SAO off: transforms, prediction and the residual tools
# alone), "filtered" (the loop filters and their controls) and "structure" (slices, segments, tiles, wavefront,
# sizes and windows).
CASES = [
    case("unfiltered-main-ctb64", "unfiltered", kodak("kodim05", 256, 128), (128, 96), UNFILTERED),
    case("unfiltered-main10", "unfiltered", kodak("kodim07", 320, 200), (128, 96), UNFILTERED, config="main10",
         depth=(10, 10)),
    case("unfiltered-ctb32", "unfiltered", kodak("kodim08", 300, 260), (96, 64), UNFILTERED + CTB32,
         trace=("coefficients",)),
    case("unfiltered-ctb16", "unfiltered", kodak("kodim13", 400, 100), (96, 64), UNFILTERED + CTB16),
    case("unfiltered-pcm", "unfiltered", ("split", kodak("kodim05", 256, 128), NOISE), (128, 64), UNFILTERED + PCM,
         qp=4, trace=("pcm",)),
    case("unfiltered-pcm-depth8-in-10", "unfiltered", ("split", kodak("kodim21", 100, 300), NOISE), (128, 64),
         UNFILTERED + PCM + ["--PCMInputBitDepthFlag=1"], config="main10", depth=(10, 10), input_depth=(8, 8), qp=4),
    case("unfiltered-bypass", "unfiltered", kodak("kodim03", 300, 200), (64, 64), UNFILTERED + BYPASS,
         trace=("bypass",)),
    case("unfiltered-transform-skip", "unfiltered", GLYPHS, (64, 64), UNFILTERED + ["--TransformSkipFast=0"], qp=22,
         trace=("transform-skip",)),
    case("unfiltered-sign-hiding-off", "unfiltered", kodak("kodim14", 200, 200), (64, 64),
         UNFILTERED + ["--SignHideFlag=0"]),
    case("unfiltered-scaling-default", "unfiltered", kodak("kodim15", 300, 150), (64, 64),
         UNFILTERED + ["--ScalingList=1"]),
    case("unfiltered-scaling-explicit", "unfiltered", kodak("kodim05", 500, 300), (64, 64), UNFILTERED, scaling=7),
    case("unfiltered-qp-delta", "unfiltered", kodak("kodim01", 200, 200), (128, 64),
         UNFILTERED + QP_DELTA + ["--CbQpOffset=3", "--CrQpOffset=-2"], trace=("cu-qp-delta",)),
    case("unfiltered-400", "unfiltered", kodak("kodim02", 300, 200), (64, 64), UNFILTERED + REXT_OFF,
         config="rext", depth=(8, 8), layout="400"),
    case("unfiltered-400-10bit", "unfiltered", kodak("kodim22", 300, 200), (64, 64), UNFILTERED + REXT_OFF,
         config="rext", depth=(10, 10), layout="400"),
    case("unfiltered-mixed-8-10", "unfiltered", kodak("kodim20", 300, 200), (64, 64), UNFILTERED, config="main10",
         depth=(8, 10)),
    case("unfiltered-mixed-10-8", "unfiltered", kodak("kodim24", 300, 200), (64, 64), UNFILTERED, config="main10",
         depth=(10, 8)),
    case("unfiltered-smoothing-off", "unfiltered", kodak("kodim23", 256, 0), (128, 64),
         UNFILTERED + ["--StrongIntraSmoothing=0"], qp=37),
    case("unfiltered-slice-disabled", "unfiltered", kodak("kodim16", 300, 200), (64, 64),
         ["--LoopFilterDisable=1", "--LoopFilterOffsetInPPS=0", "--SAO=0"]),
    case("unfiltered-tiny", "unfiltered", kodak("kodim11", 300, 200), (16, 8), UNFILTERED),
    case("filtered-deblock-sao", "filtered", kodak("kodim23", 256, 128), (128, 128), qp=37),
    case("filtered-sao", "filtered", kodak("kodim14", 0, 0), (128, 64), qp=30, trace=("sao-band", "sao-edge")),
    case("filtered-sao-10bit", "filtered", kodak("kodim21", 200, 200), (128, 64), config="main10", depth=(10, 10),
         qp=32),
    case("filtered-pps-offsets", "filtered", kodak("kodim06", 300, 200), (128, 64),
         ["--LoopFilterBetaOffset_div2=3", "--LoopFilterTcOffset_div2=-2"], qp=35),
    case("filtered-slice-override", "filtered", kodak("kodim12", 300, 200), (128, 64),
         ["--LoopFilterOffsetInPPS=0", "--LoopFilterBetaOffset_div2=-3", "--LoopFilterTcOffset_div2=4"], qp=35),
    case("filtered-pcm", "filtered", ("split", kodak("kodim05", 256, 128), NOISE), (128, 64),
         PCM + ["--PCMFilterDisableFlag=0"], qp=4),
    case("filtered-pcm-unfiltered", "filtered", ("split", kodak("kodim05", 256, 128), NOISE), (128, 64),
         PCM + ["--PCMFilterDisableFlag=1"], qp=4),
    # Bypass and lossy CUs side by side at a QP low enough for HM to choose both; the offsets keep deblocking on.
    case("filtered-bypass-mixed", "filtered", kodak("kodim03", 300, 200), (128, 64),
         ["--TransquantBypassEnable=1", "--CostMode=mixed_lossless_lossy", "--LoopFilterBetaOffset_div2=6",
          "--LoopFilterTcOffset_div2=6"], qp=8),
    case("filtered-chroma-offsets", "filtered", kodak("kodim22", 300, 200), (128, 64),
         ["--CbQpOffset=-4", "--CrQpOffset=5", "--SliceChromaQPOffsetPeriodicity=1",
          "--SliceCbQpOffsetIntraOrPeriodic=2", "--SliceCrQpOffsetIntraOrPeriodic=-3"], qp=35),
    case("filtered-400", "filtered", kodak("kodim02", 100, 100), (128, 64), REXT_OFF, config="rext", layout="400",
         qp=35),
    case("filtered-mixed-depth", "filtered", kodak("kodim20", 100, 100), (128, 64), config="main10", depth=(10, 8),
         qp=35),
    case("filtered-ctb16-qp-delta", "filtered", kodak("kodim01", 400, 100), (96, 64),
         CTB16 + ["--MaxCuDQPDepth=1", "--AdaptiveQP=1", "--MaxQPAdaptationRange=6"], qp=32),
    case("structure-slices", "structure", kodak("kodim15", 200, 100), (192, 128),
         CTB32 + ["--SliceMode=1", "--SliceArgument=5", "--LFCrossSliceBoundaryFlag=0"], qp=32,
         trace=("second-slice",)),
    case("structure-slices-bytes", "structure", kodak("kodim14", 200, 100), (192, 128),
         CTB32 + ["--SliceMode=2", "--SliceArgument=400"], qp=30),
    case("structure-dependent", "structure", kodak("kodim13", 200, 100), (192, 128),
         CTB32 + ["--SliceMode=1", "--SliceArgument=12", "--SliceSegmentMode=1", "--SliceSegmentArgument=3"], qp=32),
    # Main requires tiles of at least 256x64 luma samples.
    case("structure-tiles-uniform", "structure", kodak("kodim08", 0, 200), (768, 128),
         ["--TileUniformSpacing=1", "--NumTileColumnsMinus1=2", "--NumTileRowsMinus1=1"], qp=35),
    case("structure-tiles-explicit", "structure", kodak("kodim09", 0, 300), (512, 192),
         ["--TileUniformSpacing=0", "--NumTileColumnsMinus1=1", "--TileColumnWidthArray=4",
          "--NumTileRowsMinus1=1", "--TileRowHeightArray=2", "--LFCrossTileBoundaryFlag=0"], qp=35),
    case("structure-tiles-slices", "structure", kodak("kodim07", 0, 200), (512, 128),
         ["--TileUniformSpacing=1", "--NumTileColumnsMinus1=1", "--NumTileRowsMinus1=1", "--SliceMode=1",
          "--SliceArgument=3"], qp=35),
    case("structure-wavefront", "structure", kodak("kodim16", 200, 100), (192, 128),
         CTB32 + ["--WaveFrontSynchro=1"], qp=32),
    case("structure-wavefront-dependent", "structure", kodak("kodim17", 100, 100), (192, 128),
         CTB32 + ["--WaveFrontSynchro=1", "--SliceMode=1", "--SliceArgument=12", "--SliceSegmentMode=1",
                  "--SliceSegmentArgument=6"], qp=32),
    case("structure-window-auto", "structure", kodak("kodim19", 100, 100), (62, 46), ["--ConformanceWindowMode=1"]),
    case("structure-window-explicit", "structure", kodak("kodim18", 100, 100), (64, 64),
         ["--ConformanceWindowMode=2", "--ConfWinLeft=2", "--ConfWinRight=4", "--ConfWinTop=2", "--ConfWinBottom=6"]),
    case("structure-partial-ctbs", "structure", kodak("kodim10", 100, 100), (200, 136), qp=32),
]

# Streams HM writes in formats D2 refuses.
UNSUPPORTED_CASES = [
    case("unsupported-422", "unsupported", kodak("kodim05", 256, 128), (64, 64), REXT_OFF, config="rext",
         layout="422", classes=("layout-422",)),
    case("unsupported-444", "unsupported", kodak("kodim05", 256, 128), (64, 64), REXT_OFF, config="rext",
         layout="444", classes=("layout-444",)),
    case("unsupported-12bit", "unsupported", kodak("kodim05", 256, 128), (64, 64), REXT_OFF, config="rext",
         depth=(12, 12), classes=("depth-12",)),
    case("unsupported-range-extension", "unsupported", kodak("kodim05", 256, 128), (64, 64),
         [o for o in REXT_OFF if not o.startswith("--ImplicitResidualDPCM")] + ["--ImplicitResidualDPCM=1"],
         config="rext", classes=("range-extension",)),
]

# Slice data faults patch 3 writes, each into a stream of the decode case it names.
SLICE_DATA_FAULTS = [
    ("early-end", "unfiltered-main-ctb64", "the slice data ends before its last CTU"),
    ("qp-delta", "unfiltered-qp-delta", "a cu_qp_delta outside the range the depth allows"),
    ("escape-prefix", "unfiltered-main-ctb64", "a coeff_abs_level_remaining prefix past its 32-bit limit"),
    ("coeff-range", "unfiltered-main-ctb64", "a coefficient level outside the 16-bit range"),
]


def e(kind, name, value=None, bits=None, unit=0, occurrence=0):
    edit = {"kind": kind, "name": name, "unit": unit, "occurrence": occurrence}
    edit.update({"bits": bits} if bits is not None else {"value": value})
    return edit


def ctbs(stream):
    sps = stream.headers()["sps"][0]
    ctb = 1 << (3 + sps["log2_min_luma_coding_block_size_minus3"] + sps["log2_diff_max_min_luma_coding_block_size"])
    width, height = sps["pic_width_in_luma_samples"], sps["pic_height_in_luma_samples"]
    return -(-width // ctb), -(-height // ctb)


def past_entry_offset(stream):
    """Edits that point the first entry point past the slice data: offset_len_minus1 becomes 31 and every
    entry_point_offset_minus1 is coded again in 32 bits, the first one beyond the slice segment's bytes."""
    nal = stream.nals[stream.of_kind("slice")[0]]
    count = stream.value("slice", "num_entry_point_offsets")
    edits = [e("slice", "offset_len_minus1", 31)]
    for k in range(count):
        value = len(escape(nal.rbsp)) + 1000 if k == 0 else stream.value("slice", "entry_point_offset_minus1",
                                                                          occurrence=k)
        edits.append(e("slice", "entry_point_offset_minus1", bits=format(value, "032b"), occurrence=k))
    return edits


# Header rewrites: (id, base case, stage, exception, the edits as a function of the base stream, the rule broken).
# A stage names the NAL unit whose content is at fault: vps, sps, pps, sei or slice-header (slice-data for patch 3's
# faults, nal for a NAL unit header).
REWRITES = [
    ("malformed-sps-id", "unfiltered-main-ctb64", "sps", MALFORMED,
     lambda s: [e("sps", "sps_seq_parameter_set_id", 16)], "sps_seq_parameter_set_id above 15"),
    ("malformed-pps-id", "unfiltered-main-ctb64", "pps", MALFORMED,
     lambda s: [e("pps", "pps_pic_parameter_set_id", 64)], "pps_pic_parameter_set_id above 63"),
    ("malformed-pps-sps-missing", "unfiltered-main-ctb64", "slice-header", MALFORMED,
     lambda s: [e("pps", "pps_seq_parameter_set_id", 1)], "a PPS naming an SPS the stream does not hold"),
    ("malformed-slice-pps-missing", "unfiltered-main-ctb64", "slice-header", MALFORMED,
     lambda s: [e("slice", "slice_pic_parameter_set_id", 1)], "a slice naming a PPS the stream does not hold"),
    ("malformed-slice-pps-id", "unfiltered-main-ctb64", "slice-header", MALFORMED,
     lambda s: [e("slice", "slice_pic_parameter_set_id", 64)], "slice_pic_parameter_set_id above 63"),
    ("malformed-short-term-sets", "unfiltered-main-ctb64", "sps", MALFORMED,
     lambda s: [e("sps", "num_short_term_ref_pic_sets", 65)], "num_short_term_ref_pic_sets above 64"),
    ("malformed-width-zero", "unfiltered-main-ctb64", "sps", MALFORMED,
     lambda s: [e("sps", "pic_width_in_luma_samples", 0)], "a picture width of 0"),
    ("malformed-width-unaligned", "unfiltered-main-ctb64", "sps", MALFORMED,
     lambda s: [e("sps", "pic_width_in_luma_samples", 129)], "a picture width not a multiple of the minimum CB"),
    ("malformed-ctb-128", "unfiltered-main-ctb64", "sps", MALFORMED,
     lambda s: [e("sps", "log2_diff_max_min_luma_coding_block_size", 4)], "a CTB of 128, above 64"),
    ("malformed-min-cb", "unfiltered-main-ctb64", "sps", MALFORMED,
     lambda s: [e("sps", "log2_min_luma_coding_block_size_minus3", 4)], "a minimum CB of 128"),
    ("malformed-min-tb", "unfiltered-main-ctb64", "sps", MALFORMED,
     lambda s: [e("sps", "log2_min_luma_transform_block_size_minus2", 1)],
     "a minimum TB not below the minimum CB"),
    ("malformed-max-tb", "unfiltered-main-ctb64", "sps", MALFORMED,
     lambda s: [e("sps", "log2_diff_max_min_luma_transform_block_size", 4)], "a maximum TB of 64, above 32"),
    ("malformed-tu-depth", "unfiltered-main-ctb64", "sps", MALFORMED,
     lambda s: [e("sps", "max_transform_hierarchy_depth_intra", 5)],
     "max_transform_hierarchy_depth_intra above CtbLog2SizeY - MinTbLog2SizeY"),
    ("malformed-bit-depth", "unfiltered-main-ctb64", "sps", MALFORMED,
     lambda s: [e("sps", "bit_depth_luma_minus8", 9)], "bit_depth_luma_minus8 above 8"),
    ("malformed-poc-lsb", "unfiltered-main-ctb64", "sps", MALFORMED,
     lambda s: [e("sps", "log2_max_pic_order_cnt_lsb_minus4", 13)], "log2_max_pic_order_cnt_lsb_minus4 above 12"),
    ("malformed-window-outside", "unfiltered-main-ctb64", "sps", MALFORMED,
     lambda s: [e("sps", "conformance_window_flag", bits="1" + ue_bits(40) + ue_bits(40) + ue_bits(0) + ue_bits(0))],
     "conformance window offsets that crop more than the picture"),
    ("malformed-pcm-depth", "unfiltered-pcm", "sps", MALFORMED,
     lambda s: [e("sps", "pcm_sample_bit_depth_luma_minus1", 8)], "a PCM luma depth above the luma depth"),
    ("malformed-pcm-min-size", "unfiltered-pcm", "sps", MALFORMED,
     lambda s: [e("sps", "log2_min_pcm_luma_coding_block_size_minus3", 3)], "a minimum PCM size of 64, above 32"),
    ("malformed-pcm-max-size", "unfiltered-pcm", "sps", MALFORMED,
     lambda s: [e("sps", "log2_diff_max_min_pcm_luma_coding_block_size", 3)],
     "a maximum PCM size above Min(CtbLog2SizeY, 5)"),
    ("malformed-scaling-delta", "unfiltered-scaling-explicit", "sps", MALFORMED,
     lambda s: [e("sps", "scaling_list_delta_coef", 128)], "scaling_list_delta_coef above 127"),
    ("malformed-scaling-dc", "unfiltered-scaling-explicit", "sps", MALFORMED,
     lambda s: [e("sps", "scaling_list_dc_coef_minus8", 248)], "scaling_list_dc_coef_minus8 above 247"),
    ("malformed-scaling-reference", "unfiltered-scaling-explicit", "sps", MALFORMED,
     lambda s: [e("sps", "scaling_list_pred_matrix_id_delta", 7)],
     "a scaling_list_pred_matrix_id_delta naming a list before the first"),
    ("malformed-init-qp", "unfiltered-main-ctb64", "pps", MALFORMED,
     lambda s: [e("pps", "init_qp_minus26", 26)], "init_qp_minus26 above 25"),
    ("malformed-cb-qp-offset", "unfiltered-main-ctb64", "pps", MALFORMED,
     lambda s: [e("pps", "pps_cb_qp_offset", 13)], "pps_cb_qp_offset above 12"),
    ("malformed-cr-qp-offset", "unfiltered-main-ctb64", "pps", MALFORMED,
     lambda s: [e("pps", "pps_cr_qp_offset", -13)], "pps_cr_qp_offset below -12"),
    ("malformed-pps-beta", "filtered-pps-offsets", "pps", MALFORMED,
     lambda s: [e("pps", "pps_beta_offset_div2", 7)], "pps_beta_offset_div2 above 6"),
    ("malformed-pps-tc", "filtered-pps-offsets", "pps", MALFORMED,
     lambda s: [e("pps", "pps_tc_offset_div2", -7)], "pps_tc_offset_div2 below -6"),
    ("malformed-merge-level", "unfiltered-main-ctb64", "pps", MALFORMED,
     lambda s: [e("pps", "log2_parallel_merge_level_minus2", 5)], "Log2ParMrgLevel above CtbLog2SizeY"),
    ("malformed-tile-columns", "structure-tiles-uniform", "pps", MALFORMED,
     lambda s: [e("pps", "num_tile_columns_minus1", ctbs(s)[0])], "more tile columns than CTB columns"),
    ("malformed-tile-widths", "structure-tiles-explicit", "pps", MALFORMED,
     lambda s: [e("pps", "column_width_minus1", ctbs(s)[0])], "explicit tile columns wider than the picture"),
    ("malformed-slice-qp", "unfiltered-main-ctb64", "slice-header", MALFORMED,
     lambda s: [e("slice", "slice_qp_delta", 52 - 26 - s.value("pps", "init_qp_minus26"))], "a SliceQpY of 52"),
    ("malformed-slice-beta", "filtered-slice-override", "slice-header", MALFORMED,
     lambda s: [e("slice", "slice_beta_offset_div2", 7)], "slice_beta_offset_div2 above 6"),
    ("malformed-slice-tc", "filtered-slice-override", "slice-header", MALFORMED,
     lambda s: [e("slice", "slice_tc_offset_div2", -7)], "slice_tc_offset_div2 below -6"),
    ("malformed-slice-type", "unfiltered-main-ctb64", "slice-header", MALFORMED,
     lambda s: [e("slice", "slice_type", 1)], "a P slice in an intra picture"),
    ("malformed-slice-address", "structure-slices", "slice-header", MALFORMED,
     lambda s: [e("slice", "slice_segment_address", ctbs(s)[0] * ctbs(s)[1], unit=1)],
     "a slice_segment_address at the picture's CTB count"),
    ("malformed-slice-order", "structure-slices", "slice-header", MALFORMED,
     lambda s: [e("slice", "slice_segment_address", s.value("slice", "slice_segment_address", unit=1), unit=2)],
     "a slice segment starting where the one before it starts"),
    ("malformed-entry-count", "structure-wavefront", "slice-header", MALFORMED,
     lambda s: [e("slice", "num_entry_point_offsets", ctbs(s)[1])], "more entry points than CTB rows less one"),
    ("malformed-offset-length", "structure-wavefront", "slice-header", MALFORMED,
     lambda s: [e("slice", "offset_len_minus1", 32)], "offset_len_minus1 above 31"),
    ("malformed-entry-offset", "structure-wavefront", "slice-header", MALFORMED, past_entry_offset,
     "an entry point past the end of the slice data"),
    ("malformed-sei-size", "unfiltered-main-ctb64", "sei", MALFORMED,
     lambda s: [e("sei", "payload_size", 200)], "an SEI payload larger than the bytes left in its NAL unit"),
    ("unsupported-multilayer", "unfiltered-main-ctb64", "sps", UNSUPPORTED,
     lambda s: [e("sps", "sps_extension_present_flag", bits="1" + "01000000")], "sps_multilayer_extension_flag"),
    ("unsupported-3d", "unfiltered-main-ctb64", "sps", UNSUPPORTED,
     lambda s: [e("sps", "sps_extension_present_flag", bits="1" + "00100000")], "sps_3d_extension_flag"),
    ("unsupported-scc", "unfiltered-main-ctb64", "sps", UNSUPPORTED,
     lambda s: [e("sps", "sps_extension_present_flag", bits="1" + "00010000")], "sps_scc_extension_flag"),
    ("unsupported-pps-range-extension", "unfiltered-main-ctb64", "pps", UNSUPPORTED,
     lambda s: [e("pps", "pps_extension_present_flag", bits="1" + "10000000")], "pps_range_extension_flag"),
]


def truncations(stream):
    """(id, stage, bytes, rule): NAL units cut short and NAL unit headers with a forbidden value."""
    sps = stream.of_kind("sps")[0]
    slice_index = stream.of_kind("slice")[0]
    sps_payload = stream.nals[sps].header + escape(stream.nals[sps].rbsp)
    slice_payload = stream.nals[slice_index].header + escape(stream.nals[slice_index].rbsp)
    forbidden = bytes([stream.nals[sps].header[0] | 0x80]) + sps_payload[1:]
    temporal = sps_payload[:1] + bytes([sps_payload[1] & 0xf8]) + sps_payload[2:]
    return [
        ("malformed-sps-truncated", "sps", stream.serialize({sps: sps_payload[:len(sps_payload) // 2]}),
         "an SPS cut in half"),
        ("malformed-slice-truncated", "slice-header", stream.serialize({slice_index: slice_payload[:3]}),
         "a slice segment cut inside its header"),
        ("malformed-forbidden-bit", "nal", stream.serialize({sps: forbidden}), "forbidden_zero_bit set"),
        ("malformed-temporal-id", "nal", stream.serialize({sps: temporal}), "nuh_temporal_id_plus1 of 0"),
    ]


# Rewrites that keep the stream decodable: syntax HM's encoder never writes.
DECODABLE_REWRITES = [
    ("structure-extra-slice-header-bits", "unfiltered-main-ctb64",
     lambda s: [e("pps", "num_extra_slice_header_bits", 2),
                e("slice", "slice_type", bits="01" + ue_bits(s.value("slice", "slice_type")))],
     "num_extra_slice_header_bits of 2, each slice_reserved_flag present"),
    ("structure-header-extension", "unfiltered-main-ctb64",
     lambda s: [e("pps", "slice_segment_header_extension_present_flag", 1),
                e("slice", s.nals[s.of_kind("slice")[0]].elements[-1][0],
                  bits=code_bits(s.nals[s.of_kind("slice")[0]].elements[-1][1],
                                 s.nals[s.of_kind("slice")[0]].elements[-1][2]) + ue_bits(3) + "101010101100110011110000")],
     "a three-byte slice segment header extension"),
]


# -- The syntax trace -----------------------------------------------------------------------------------------------

TRACE_TESTS = {
    "pcm": lambda name, v: name == "pcm_flag" and v[-1] == "1",
    "bypass": lambda name, v: name == "cu_transquant_bypass_flag" and v[-1] == "1",
    "transform-skip": lambda name, v: name == "transform_skip_flag" and v[-1] == "1",
    "sao-band": lambda name, v: name == "sao" and v[1] == "1" and v[2] == "4",
    "sao-edge": lambda name, v: name == "sao" and v[1] == "1" and v[2] != "4",
    "cu-qp-delta": lambda name, v: name == "cu_qp_delta" and v[0] != "0",
    "coefficients": lambda name, v: name == "last_sig_coeff",
    "second-slice": lambda name, v: name == "slice_segment" and v[1] != "0",
}


def trace_ctus(trace_text, wanted):
    """The fewest leading CTUs whose trace lines (as hevc_vectors.first_ctus keeps them) hold each wanted element."""
    first = {}
    seen = 0
    for line in trace_text.splitlines():
        if not line.startswith("@ "):
            continue
        fields = line[2:].split()
        name, values = fields[0], fields[3:]
        if name == "ctu":
            seen += 1
            continue
        for want in wanted:
            if want not in first and TRACE_TESTS[want](name, values):
                first[want] = max(seen, 1)
    missing = [want for want in wanted if want not in first]
    if missing:
        raise CorpusError(f"the trace holds no {', '.join(missing)}")
    ctus = max(first.values())
    if ctus > MAX_TRACE_CTUS:
        raise CorpusError(f"the trace needs {ctus} CTUs to hold {', '.join(wanted)}, above {MAX_TRACE_CTUS}")
    return ctus


# -- Writing the corpus ---------------------------------------------------------------------------------------------

def sha256(data):
    return hashlib.sha256(data).hexdigest()


def source_names(source):
    if source[0] == "kodak":
        return [source[1]]
    if source[0] == "split":
        return source_names(source[1]) + source_names(source[2])
    return []


def origin_of(c, pins):
    width, height = c["size"]
    parts = []
    for part in ([c["source"]] if c["source"][0] != "split" else [c["source"][1], c["source"][2]]):
        if part[0] == "kodak":
            parts.append(f"{part[1]}.png at {part[2]},{part[3]}")
        else:
            parts.append(f"the seeded {part[1]} pattern (seed {part[2]})")
    return (f"{pins['hm']['version']} TAppEncoder ({CONFIGS[c['config']]}), {width}x{height} from "
            + (" beside ".join(parts) if len(parts) > 1 else parts[0]))


def recipe_of(c):
    recipe = {"source": list(c["source"]), "size": list(c["size"]), "config": CONFIGS[c["config"]],
              "layout": c["layout"], "depth": list(c["depth"]), "qp": c["qp"], "options": c["options"]}
    if c["inputDepth"] != c["depth"]:
        recipe["inputDepth"] = list(c["inputDepth"])
    if c["scalingList"] is not None:
        recipe["scalingListSeed"] = c["scalingList"]
    return json.loads(json.dumps(recipe))


def licence_of(c):
    return "Kodak-unrestricted" if source_names(c["source"]) else "generated"


def decode_row(c, data, analysis, pins, classes, origin, recipe=None):
    row = {"id": c["id"], "file": f"cases/{c['id']}.hevc", "sha256": sha256(data), "bytes": len(data),
           "origin": origin, "licence": licence_of(c), "group": c["group"], "classes": classes,
           "expected": {"outcome": "decode", "pictures": len(analysis["pictures"])},
           "ruling": "D2: every Main and Main 10 tool, and 4:0:0 under decision 1, decodes to the hash SEI"}
    if recipe:
        row["recipe"] = recipe
    if c.get("trace"):
        row["trace"] = trace_ctus(analysis["trace"], c["trace"])
    row["pictures"] = analysis["pictures"]
    row["parameterSets"] = {kind: analysis["headers"][kind] for kind in ("vps", "sps", "pps")}
    row["sliceHeaders"] = analysis["headers"]["slices"]
    row["uses"] = uses_of(analysis)
    return row


def fault_row(case_id, base, data, stage, exception, rule, fault, group):
    ruling = ("D2: a format or extension outside Main and Main 10 is refused" if exception == UNSUPPORTED
              else "D11: a value or count outside its range is malformed")
    return {"id": case_id, "file": f"cases/{case_id}.hevc", "sha256": sha256(data), "bytes": len(data),
            "origin": f"{base['id']} with {rule}", "licence": base["licence"], "group": group,
            "classes": [group, f"stage-{stage}"], "expected": {"outcome": "exception", "exception": exception,
                                                               "stage": stage},
            "ruling": ruling, "base": base["id"], "fault": fault}


def build(tools, work):
    try:
        return build_rows(tools, work)
    except CorpusError as error:
        raise CorpusError(f"{_current[0]}: {error}") from None


_current = [""]


def build_rows(tools, work):
    pins = tools.pins
    rows = []
    streams = {}
    for c in CASES:
        _current[0] = c["id"]
        case_work = os.path.join(work, c["id"])
        os.makedirs(case_work)
        data = tools.encode(c, case_work)
        analysis = tools.decode(data, case_work)
        classes = sorted({c["group"], *c["classes"]})
        rows.append((decode_row(c, data, analysis, pins, classes, origin_of(c, pins), recipe_of(c)), data))
        streams[c["id"]] = (c, analysis["stream"], rows[-1][0])
    for case_id, base_id, edits, rule in DECODABLE_REWRITES:
        _current[0] = case_id
        c, stream, base = streams[base_id]
        data = stream.edit(edits(stream))
        case_work = os.path.join(work, case_id)
        os.makedirs(case_work)
        analysis = tools.decode(data, case_work)
        derived = dict(c, id=case_id, group="structure", trace=())
        row = decode_row(derived, data, analysis, pins, ["structure", "rewritten"], f"{base_id} with {rule}")
        row["base"] = base_id
        rows.append((row, data))
    for case_id, base_id, stage, exception, edits, rule in REWRITES:
        _current[0] = case_id
        _, stream, base = streams[base_id]
        edit_list = edits(stream)
        check = stream.edit([dict(x, value=stream.value(x["kind"], x["name"], x["unit"], x["occurrence"]))
                             for x in edit_list if "value" in x])
        if check != stream.data:
            raise CorpusError(f"{case_id}: rewriting its elements with their own values changes the stream")
        data = stream.edit(edit_list)
        fault = [{key: x[key] for key in ("kind", "name", "unit", "occurrence")}
                 | {"from": stream.value(x["kind"], x["name"], x["unit"], x["occurrence"])}
                 | ({"to": x["value"]} if "value" in x else {"bits": x["bits"]}) for x in edit_list]
        group = "unsupported" if exception == UNSUPPORTED else "malformed"
        rows.append((fault_row(case_id, base, data, stage, exception, rule, fault, group), data))
    _, stream, base = streams["unfiltered-main-ctb64"]
    for case_id, stage, data, rule in truncations(stream):
        rows.append((fault_row(case_id, base, data, stage, MALFORMED, rule, {"rule": rule}, "malformed"), data))
    for kind, base_id, rule in SLICE_DATA_FAULTS:
        _current[0] = kind
        c, _, base = streams[base_id]
        case_work = os.path.join(work, f"fault-{kind}")
        os.makedirs(case_work)
        faulted = dict(c, options=c["options"] + [f"--MalformedSliceData={kind}"])
        data = tools.encode(faulted, case_work)
        row = fault_row(f"malformed-slice-data-{kind}", base, data, "slice-data", MALFORMED, rule,
                        {"malformedSliceData": kind}, "malformed")
        row["origin"] = f"{base_id}'s recipe with patch 3's --MalformedSliceData={kind}: {rule}"
        rows.append((row, data))
    for c in UNSUPPORTED_CASES:
        _current[0] = c["id"]
        case_work = os.path.join(work, c["id"])
        os.makedirs(case_work)
        data = tools.encode(c, case_work)
        tools.hashes(data, case_work)
        stage = "sps"
        rows.append(({"id": c["id"], "file": f"cases/{c['id']}.hevc", "sha256": sha256(data), "bytes": len(data),
                      "origin": origin_of(c, pins), "licence": licence_of(c), "group": "unsupported",
                      "classes": sorted({"unsupported", "stage-sps", *c["classes"]}),
                      "expected": {"outcome": "exception", "exception": UNSUPPORTED, "stage": stage},
                      "ruling": "D2: a format or extension outside Main and Main 10 is refused",
                      "recipe": recipe_of(c)}, data))
    ids = [row["id"] for row, _ in rows]
    if len(set(ids)) != len(ids):
        raise CorpusError("two cases share an id")
    return rows


def de265_version(pins):
    de265 = next(entry for entry in pins["libheif"]["sources"] if entry["name"] == "libde265")
    return re.search(r"/v(\d+(?:\.\d+)*)/", de265["url"]).group(1)


def write_corpus(out, rows, pins):
    with open(hevc_build.SOURCE, encoding="utf-8") as f:
        committed = json.load(f)
    total = sum(len(data) for _, data in rows)
    if total > BYTE_CAP:
        raise CorpusError(f"the corpus is {total} bytes, above its {BYTE_CAP}-byte cap")
    os.makedirs(os.path.join(out, "cases"))
    for row, data in rows:
        with open(os.path.join(out, row["file"]), "wb") as f:
            f.write(data)
    source = {key: committed[key] for key in ("set", "generator", "build", "hm", "patches")}
    source.update({
        "oracle": f"libde265 {de265_version(pins)} dec265 (MIT sample program; libde265 itself LGPL 3, run only)",
        "sources": "tests/assets/verification/benchmark/png/images/kodim*.png (Git LFS)",
        "licences": LICENCES, "byteCap": BYTE_CAP, "bytes": total,
        "groups": {"unfiltered": "deblocking and SAO off", "filtered": "the loop filters and their controls",
                   "structure": "slices, segments, tiles, wavefront, sizes, windows and header syntax HM never "
                                "writes", "malformed": "one D11 violation each", "unsupported": "one D2 refusal each"},
    })
    for name, value in (("source.json", source),
                        ("cases.json", {"schemaVersion": 1, "cases": sorted((r for r, _ in rows), key=lambda r: r["id"])})):
        with open(os.path.join(out, name), "w", encoding="utf-8", newline="\n") as f:
            f.write(render_json(value) + "\n")
    print(f"hevc: {len(rows)} cases, {total} bytes written")


def _flat(value):
    return not isinstance(value, (dict, list)) or (
        isinstance(value, list) and all(not isinstance(v, (dict, list)) for v in value))


def render_json(value, indent=0):
    """JSON with one space of indent per level, a list of scalars or an object of such values on one line."""
    if _flat(value) or (isinstance(value, dict) and all(_flat(v) for v in value.values())):
        return json.dumps(value, separators=(", ", ": "))
    pad = " " * (indent + 1)
    if isinstance(value, list):
        items = [pad + render_json(v, indent + 1) for v in value]
        return "[\n" + ",\n".join(items) + "\n" + " " * indent + "]"
    items = [f"{pad}{json.dumps(k)}: {render_json(v, indent + 1)}" for k, v in value.items()]
    return "{\n" + ",\n".join(items) + "\n" + " " * indent + "}"


def inputs():
    names = sorted({name for c in CASES + UNSUPPORTED_CASES for name in source_names(c["source"])})
    return [os.path.relpath(os.path.join(KODAK, f"{name}.png"), REPO).replace(os.sep, "/") for name in names]


def main(argv):
    parser = argparse.ArgumentParser(prog="hevc_generate.py", description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--out")
    mode.add_argument("--inputs", action="store_true")
    args = parser.parse_args(argv)
    if args.inputs:
        print("\n".join(inputs()))
        return 0
    out = os.path.abspath(args.out)
    if os.path.lexists(out):
        raise CorpusError(f"out-dir exists: {out}")
    tools = Tools(hevc_build.load_pins())
    with tempfile.TemporaryDirectory(prefix="hevc-generate-") as work:
        rows = build(tools, work)
        staging = os.path.join(work, "out")
        write_corpus(staging, rows, tools.pins)
        shutil.copytree(staging, out)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv[1:]))
    except (CorpusError, OSError, ValueError, KeyError, subprocess.TimeoutExpired) as error:
        print(f"::error::hevc_generate: {error}", file=sys.stderr)
        sys.exit(1)
