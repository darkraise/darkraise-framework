#!/usr/bin/env python3
"""Generates conformance/hevc-jctvc: the JCT-VC HEVC_v1 conformance bitstreams of ITU-T H.265.1, each cut to its
parameter sets and its all-intra access units.

    hevc_jctvc_generate.py --out <dir>            write source.json and cases.json into <dir>, which must not exist
    hevc_jctvc_generate.py --materialize <dir>    fetch every row's zip by its pin, cut it and write cases/<id>.hevc
    hevc_jctvc_generate.py --pin                  rewrite hevc_jctvc.json from ITU's directory listing (each zip's
                                                  SHA-256 and size, as downloaded)

H.265.1 makes the bitstreams an electronic attachment of the Recommendation, published under ITU's notice "All rights
reserved. No part of this publication may be reproduced, by any means whatsoever, without the prior written permission
of ITU"; the zips carry no other licence. So no stream is committed: the set is generated, gate nightly, and
--materialize fetches each zip by the pin its row carries and cuts it again (no reference decoder needed).

The cut keeps every VPS, SPS, PPS, end of sequence and end of bitstream NAL unit, and every access unit whose slice
segments are all I slices (an IRAP picture or an intra non-IRAP one), with its other non-VCL NAL units. Generation
checks, with the patched HM of hevc_build.py:
  - HM's decode of the whole stream equals the zip's own MD5 of the decoded YUV (its .md5 files, or its .yuv);
  - HM's decode of the cut stream checks every kept picture's hash SEI, and gives each kept picture exactly the
    samples the whole stream's decode gave it.
A row records each kept picture in decoding order: its NAL unit type, POC, size, layout and depths, the hash SEI
(MD5, CRC or checksum, as the stream carries it, or null) and the MD5s of its cropped output planes as 16-bit
little-endian samples. A zip the checks refuse is listed in source.json's "excluded" with the reason."""

import argparse
import concurrent.futures
import hashlib
import json
import os
import re
import shutil
import sys
import tempfile
import urllib.request
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, HERE)

import generate  # noqa: E402
import hevc_build  # noqa: E402
import hevc_generate  # noqa: E402
from hevc_generate import CorpusError, render_json, run  # noqa: E402

CORPUS = "hevc-jctvc"
DEFAULT_ROOT = os.path.join(REPO, "tests", "assets", "verification", "conformance")
PINS = os.path.join(HERE, "hevc_jctvc.json")
LISTING = "https://www.itu.int/wftp3/av-arch/jctvc-site/bitstream_exchange/draft_conformance/HEVC_v1/"
LICENCE = "ITU-T-H.265.1"
LICENCES = {
    LICENCE: "an electronic attachment of Recommendation ITU-T H.265.1, (c) ITU, all rights reserved: no "
             "reproduction without ITU's prior written permission, so fetched by its pin and never committed",
}
HASH_TYPES = {0: "md5", 1: "crc", 2: "checksum"}
# HM's per-picture line: "[MD5:<y>,<u>,<v>,(OK)]", "[CRC:...]", "[Checksum:...]", or "[:,(unk)]" without a hash SEI.
# HM prints some warnings without a newline, so a picture's line can start in the middle of an output line.
POC_LINE = re.compile(r"POC\s+(-?\d+)\s+TId:[^\n]*?\[(MD5|CRC|Checksum|):([^\]]*)\]")
# Reserved VCL NAL unit types, which a decoder ignores (H.265 7.4.2.2): never parsed, and dropped by the cut.
RESERVED_VCL = {*range(10, 16), *range(22, 32)}
IRAP = range(16, 24)
FETCH_WORKERS = 8


# -- Bits -----------------------------------------------------------------------------------------------------------

class Bits:
    def __init__(self, rbsp):
        self.data = rbsp
        self.pos = 0

    def u(self, n):
        value = 0
        for _ in range(n):
            if self.pos >= 8 * len(self.data):
                raise CorpusError("a header read past its NAL unit")
            value = (value << 1) | ((self.data[self.pos >> 3] >> (7 - (self.pos & 7))) & 1)
            self.pos += 1
        return value

    def ue(self):
        zeros = 0
        while self.u(1) == 0:
            zeros += 1
            if zeros > 31:
                raise CorpusError("an exp-Golomb code longer than 32 bits")
        return (1 << zeros) - 1 + self.u(zeros)


def profile_tier_level(bits, max_sub_layers_minus1):
    bits.u(88)
    bits.u(8)
    present = [(bits.u(1), bits.u(1)) for _ in range(max_sub_layers_minus1)]
    if max_sub_layers_minus1 > 0:
        bits.u(2 * (8 - max_sub_layers_minus1))
    for profile, level in present:
        bits.u(88 if profile else 0)
        bits.u(8 if level else 0)


def parse_sps(rbsp):
    """The SPS fields the cut and the output planes need."""
    bits = Bits(rbsp)
    bits.u(4)
    max_sub_layers_minus1 = bits.u(3)
    bits.u(1)
    profile_tier_level(bits, max_sub_layers_minus1)
    sps = {"id": bits.ue(), "chroma_format_idc": bits.ue()}
    if sps["chroma_format_idc"] == 3:
        bits.u(1)
    sps["pic_width_in_luma_samples"], sps["pic_height_in_luma_samples"] = bits.ue(), bits.ue()
    sps["conformance_window_flag"] = bits.u(1)
    for name in ("conf_win_left_offset", "conf_win_right_offset", "conf_win_top_offset", "conf_win_bottom_offset"):
        sps[name] = bits.ue() if sps["conformance_window_flag"] else 0
    sps["bit_depth_luma_minus8"], sps["bit_depth_chroma_minus8"] = bits.ue(), bits.ue()
    bits.ue()
    first = 0 if bits.u(1) else max_sub_layers_minus1
    for _ in range(first, max_sub_layers_minus1 + 1):
        bits.ue(), bits.ue(), bits.ue()
    log2_min_cb = bits.ue() + 3
    log2_ctb = log2_min_cb + bits.ue()
    ctb = 1 << log2_ctb
    width_ctbs = -(-sps["pic_width_in_luma_samples"] // ctb)
    height_ctbs = -(-sps["pic_height_in_luma_samples"] // ctb)
    sps["address_bits"] = (width_ctbs * height_ctbs - 1).bit_length()
    return sps


def parse_pps(rbsp):
    bits = Bits(rbsp)
    return {"id": bits.ue(), "sps": bits.ue(), "dependent_slice_segments_enabled_flag": bits.u(1),
            "output_flag_present_flag": bits.u(1), "num_extra_slice_header_bits": bits.u(3)}


def parse_slice(nal_type, rbsp, ppss, spss):
    """(first_slice_segment_in_pic_flag, dependent, slice_type or None for a dependent segment, pic_output_flag,
    the PPS id) of a slice segment header."""
    bits = Bits(rbsp)
    first = bits.u(1)
    if nal_type in IRAP:
        bits.u(1)
    pps_id = bits.ue()
    if pps_id not in ppss:
        raise CorpusError(f"a slice segment names PPS {pps_id}, which no earlier NAL unit holds")
    pps = ppss[pps_id]
    if pps["sps"] not in spss:
        raise CorpusError(f"PPS {pps_id} names SPS {pps['sps']}, which no earlier NAL unit holds")
    dependent = 0
    if not first:
        if pps["dependent_slice_segments_enabled_flag"]:
            dependent = bits.u(1)
        bits.u(spss[pps["sps"]]["address_bits"])
    if dependent:
        return first, 1, None, None, pps_id
    bits.u(pps["num_extra_slice_header_bits"])
    slice_type = bits.ue()
    output = bits.u(1) if pps["output_flag_present_flag"] else 1
    return first, 0, slice_type, output, pps_id


# -- Access units and the cut ---------------------------------------------------------------------------------------

def nal_units(data):
    """[(start code length, NAL bytes)] with the zero bytes that trail a NAL unit (trailing_zero_8bits) dropped."""
    units = []
    for length, payload in hevc_generate.split_annexb(data):
        units.append((length, payload.rstrip(b"\x00")))
    return units


AU_STARTS = {32, 33, 34, 35, 39, *range(41, 45), *range(48, 56)}


def analyse(data):
    """(the stream's NAL units, its access units in decoding order). An access unit is {nals: [(index, type)], slices:
    [slice_type of each segment], type: its first VCL NAL unit's type, output: pic_output_flag, sps, pps: the
    parameter sets it activates}. A new one starts at the first slice segment of a picture or at an AUD, parameter
    set, prefix SEI or reserved start type after a picture's slices (H.265 7.4.2.4.4)."""
    units = nal_units(data)
    spss, ppss = {}, {}
    aus, current = [], None
    for index, (_, payload) in enumerate(units):
        if len(payload) < 2 or payload[0] & 0x80:
            raise CorpusError(f"NAL unit {index} is empty or has its forbidden bit set")
        nal_type = (payload[0] >> 1) & 63
        layer = ((payload[0] & 1) << 5) | (payload[1] >> 3)
        if layer:
            raise CorpusError(f"NAL unit {index} has nuh_layer_id {layer}")
        rbsp = hevc_generate.unescape(payload[2:])
        slice_header = parse_slice(nal_type, rbsp, ppss, spss) if nal_type < 32 and nal_type not in RESERVED_VCL \
            else None
        starts = bool(current and current["slices"]) and (
            (slice_header is not None and slice_header[0]) or nal_type in AU_STARTS)
        if current is None or starts:
            current = {"nals": [], "slices": [], "type": None, "output": 1, "sps": None, "pps": None}
            aus.append(current)
        current["nals"].append((index, nal_type))
        if nal_type == 33:
            sps = parse_sps(rbsp)
            spss[sps["id"]] = sps
        elif nal_type == 34:
            pps = parse_pps(rbsp)
            ppss[pps["id"]] = pps
        elif slice_header is not None:
            _, _, slice_type, output, pps_id = slice_header
            if current["type"] is None:
                current["type"], current["output"] = nal_type, output
                current["pps"] = dict(ppss[pps_id])
                current["sps"] = dict(spss[ppss[pps_id]["sps"]])
            current["slices"].append(slice_type if slice_type is not None else current["slices"][-1])
    return units, aus


def is_intra(au):
    return bool(au["slices"]) and all(t == 2 for t in au["slices"])


def cut(data):
    """(the cut stream's bytes, the indexes of the kept access units in decoding order)."""
    units, aus = analyse(data)
    keep, kept = set(), []
    for number, au in enumerate(aus):
        intra = is_intra(au)
        if intra:
            kept.append(number)
        for index, nal_type in au["nals"]:
            if nal_type in RESERVED_VCL:
                continue
            if intra or nal_type in (32, 33, 34, 36, 37):
                keep.add(index)
    if not kept:
        raise CorpusError("no access unit is all-intra")
    if aus[kept[0]]["type"] not in IRAP:
        raise CorpusError(f"the first kept picture is NAL unit type {aus[kept[0]]['type']}, not an IRAP picture")
    out = bytearray()
    for index, (length, payload) in enumerate(units):
        if index in keep:
            out += b"\x00" * (length - 3) + b"\x00\x00\x01" + payload
    return bytes(out), kept


def hash_seis(data):
    """{access unit index: {type, y, u, v}}: the decoded picture hash SEI of each access unit that carries one."""
    units, aus = analyse(data)
    found = {}
    for number, au in enumerate(aus):
        for index, nal_type in au["nals"]:
            if nal_type not in (39, 40):
                continue
            rbsp = hevc_generate.unescape(units[index][1][2:])
            for payload_type, body in sei_messages(rbsp):
                if payload_type == 132:
                    components = 1 if au["sps"] and au["sps"]["chroma_format_idc"] == 0 else 3
                    found[number] = picture_hash(body, components)
    return found


def sei_messages(rbsp):
    pos, messages = 0, []
    while pos < len(rbsp) and not (rbsp[pos] == 0x80 and pos == len(rbsp) - 1):
        values = []
        for _ in range(2):
            value = 0
            while rbsp[pos] == 0xFF:
                value += 255
                pos += 1
            value += rbsp[pos]
            pos += 1
            values.append(value)
        payload_type, size = values
        messages.append((payload_type, rbsp[pos:pos + size]))
        pos += size
    return messages


def picture_hash(body, components):
    kind = HASH_TYPES.get(body[0])
    if kind is None:
        raise CorpusError(f"a decoded picture hash SEI of hash_type {body[0]}")
    size = {"md5": 16, "crc": 2, "checksum": 4}[kind]
    values = [body[1 + size * c:1 + size * (c + 1)] for c in range(components)]
    if kind == "md5":
        out = [v.hex() for v in values]
    else:
        out = [int.from_bytes(v, "big") for v in values]
    return {"type": kind, **dict(zip("yuv", out))}


# -- Output pictures ------------------------------------------------------------------------------------------------

def output_order(pictures):
    """The indexes of pictures (decoding order, each {poc, output, cvsStart}) in HM's output order: by POC within each
    coded video sequence."""
    sequences = []
    for n, picture in enumerate(pictures):
        if picture["cvsStart"] or not sequences:
            sequences.append([])
        sequences[-1].append(n)
    order = []
    for sequence in sequences:
        order += sorted((n for n in sequence if pictures[n]["output"]), key=lambda n: pictures[n]["poc"])
    return order


def frame_count(data, planes):
    """The number of whole frames of one geometry in HM's output."""
    wide = max(depth for _, _, depth in planes) > 8
    size = sum(width * height for width, height, _ in planes) * (2 if wide else 1)
    if len(data) % size:
        raise CorpusError(f"HM's output of {len(data)} bytes is not whole frames of {size} bytes")
    return len(data) // size


def output_frames(data, planes_of, order):
    """{decoding index: [plane bytes as 16-bit little-endian samples]} from HM's output file, its pictures in order."""
    frames, pos = {}, 0
    for n in order:
        planes = planes_of[n]
        wide = max(depth for _, _, depth in planes) > 8
        picture = []
        for width, height, _ in planes:
            size = width * height * (2 if wide else 1)
            raw = data[pos:pos + size]
            if len(raw) != size:
                raise CorpusError("HM's output is shorter than its pictures")
            pos += size
            picture.append(raw if wide else b"".join(bytes((v, 0)) for v in raw))
        frames[n] = picture
    if pos != len(data):
        raise CorpusError(f"HM wrote {len(data) - pos} bytes beyond its pictures' planes")
    return frames


def poc_lines(stdout):
    """[(POC, hash kind or "", the hash fields with HM's verdict last)] of each picture HM decoded, in decoding
    order."""
    return [(int(m.group(1)), m.group(2), m.group(3).split(",")) for m in POC_LINE.finditer(stdout)]


class Decoder:
    def __init__(self, pins):
        problems = hevc_build.check(pins)
        if problems:
            raise CorpusError("; ".join(problems) + " (run python3 tools/conformance/hevc_build.py)")
        self.decoder = hevc_build.tool_path("TAppDecoder", pins)

    def decode(self, data, work, name):
        """(HM's decoding-order lines [(poc, hash kind, fields)], HM's output bytes)."""
        stream, out = os.path.join(work, f"{name}.hevc"), os.path.join(work, f"{name}.yuv")
        with open(stream, "wb") as f:
            f.write(data)
        result = run([self.decoder, "-b", stream, "-o", out, "-d", 0])
        lines = poc_lines(result.stdout)
        with open(out, "rb") as f:
            output = f.read()
        os.remove(stream)
        os.remove(out)
        return lines, output


def decoded_pictures(aus, lines):
    """Each access unit HM decodes, in decoding order, as {au, type, output, cvsStart, poc}. An IRAP picture has
    NoRaslOutputFlag set when it is IDR or BLA, or first in the stream or after an end of sequence; it then starts a
    coded video sequence, and its RASL pictures are not decoded (H.265 8.1.3)."""
    pictures, no_rasl, after_eos = [], False, True
    for number, au in enumerate(aus):
        eos = any(t == 36 for _, t in au["nals"])
        if au["slices"]:
            start = False
            if au["type"] in IRAP:
                no_rasl = start = au["type"] != 21 or after_eos
            if not (au["type"] in (8, 9) and no_rasl):
                pictures.append({"au": number, "type": au["type"], "output": au["output"], "cvsStart": start})
            after_eos = eos
        else:
            after_eos = after_eos or eos
    if len(pictures) != len(lines):
        raise CorpusError(f"HM decoded {len(lines)} pictures, the stream holds {len(pictures)} it would decode")
    for picture, (poc, _, _) in zip(pictures, lines):
        picture["poc"] = poc
    return pictures


def planes_of(au):
    return hevc_generate.output_planes(au["sps"])


# -- The zips -------------------------------------------------------------------------------------------------------

def load_pins():
    with open(PINS, encoding="utf-8") as f:
        return json.load(f)


def fetch_zip(pins, name):
    entry = pins["zips"][name]
    return generate.fetch({"url": pins["base"] + name, "sha256": entry["sha256"]})


def zip_contents(path):
    """(the .bit member's name and bytes, the YUV MD5s the zip states, the .bit MD5s it states)."""
    with zipfile.ZipFile(path) as archive:
        names = [n for n in archive.namelist() if not n.endswith("/")]
        bits = [n for n in names if n.lower().endswith((".bit", ".bin"))]
        if len(bits) != 1:
            raise CorpusError(f"the zip holds {len(bits)} bitstreams ({', '.join(bits) or 'none'})")
        stream = archive.read(bits[0])
        yuv_md5s, bit_md5s = set(), set()
        for name in names:
            lower = name.lower()
            if lower.endswith(".yuv"):
                digest = hashlib.md5()
                with archive.open(name) as f:
                    for block in iter(lambda: f.read(1 << 20), b""):
                        digest.update(block)
                yuv_md5s.add(digest.hexdigest())
            elif lower.endswith(".md5") or lower.endswith("_md5.txt"):
                text = archive.read(name).decode("latin-1")
                for line in text.splitlines():
                    if line.lstrip().startswith("#"):
                        continue
                    match = re.search(r"\b([0-9a-fA-F]{32})\b", line)
                    if not match:
                        continue
                    target = line[match.end():].lower()
                    if ".bit" in target or ".bin" in target:
                        bit_md5s.add(match.group(1).lower())
                    else:
                        yuv_md5s.add(match.group(1).lower())
    return bits[0], stream, yuv_md5s, bit_md5s


def case_id(name):
    return os.path.splitext(name)[0]


def row_for(name, pins, decoder, work):
    member, stream, yuv_md5s, bit_md5s = zip_contents(fetch_zip(pins, name))
    if bit_md5s and hashlib.md5(stream).hexdigest() not in bit_md5s:
        raise CorpusError(f"{member}'s MD5 is none of the zip's ({', '.join(sorted(bit_md5s))})")
    if not yuv_md5s:
        raise CorpusError("the zip states no MD5 of the decoded YUV")
    _, aus = analyse(stream)
    lines, output = decoder.decode(stream, work, "whole")
    if hashlib.md5(output).hexdigest() not in yuv_md5s:
        raise CorpusError(f"HM's decode has MD5 {hashlib.md5(output).hexdigest()}, the zip states "
                          f"{', '.join(sorted(yuv_md5s))}")
    pictures = decoded_pictures(aus, lines)
    geometry = {n: planes_of(aus[p["au"]]) for n, p in enumerate(pictures)}
    try:
        whole = output_frames(output, geometry, output_order(pictures))
        by_au = {p["au"]: whole[n] for n, p in enumerate(pictures) if n in whole}
        known = None
    except CorpusError:
        # A stream whose output HM's bumping or no_output_of_prior_pics shapes otherwise than output_order models
        # (BUMPING, NoOutPrior, HRD): with one geometry throughout, each kept picture must equal one of HM's frames.
        if len({tuple(g) for g in geometry.values()}) != 1:
            raise
        frames = output_frames(output, {n: geometry[0] for n in range(frame_count(output, geometry[0]))},
                               range(frame_count(output, geometry[0])))
        by_au, known = {}, {tuple(frame) for frame in frames.values()}

    data, kept = cut(stream)
    _, cut_aus = analyse(data)
    cut_lines, cut_output = decoder.decode(data, work, "cut")
    cut_pictures = decoded_pictures(cut_aus, cut_lines)
    if len(cut_pictures) != len(kept):
        raise CorpusError(f"HM decoded {len(cut_pictures)} pictures of the cut stream, which keeps {len(kept)}")
    cut_frames = output_frames(cut_output, {n: planes_of(cut_aus[p["au"]]) for n, p in enumerate(cut_pictures)},
                               output_order(cut_pictures))
    seis = hash_seis(data)
    rows = []
    for n, (picture, (poc, kind, fields)) in enumerate(zip(cut_pictures, cut_lines)):
        au = cut_aus[picture["au"]]
        sei = seis.get(picture["au"])
        if kind and fields[-1] != "(OK)":
            raise CorpusError(f"HM's hash check of the cut stream's picture {n} (POC {poc}) failed: {fields}")
        if bool(kind) != bool(sei):
            raise CorpusError(f"picture {n}: HM reads hash {kind or 'none'}, the SEI parse {sei and sei['type']}")
        frame = cut_frames.get(n)
        reference = by_au.get(kept[n]) if known is None else (frame if frame and tuple(frame) in known else None)
        if frame is not None and reference is not None and frame != reference:
            raise CorpusError(f"the cut stream's picture {n} (POC {poc}) differs from the whole stream's decode")
        if (frame is None or reference is None) and (au["output"] or frame is not None or reference is not None):
            raise CorpusError(f"picture {n} (POC {poc}) is not output by both decodes")
        if frame is None and not sei:
            raise CorpusError(f"picture {n} (POC {poc}) is not output (pic_output_flag 0) and has no hash SEI")
        planes = planes_of(au)
        sps = au["sps"]
        rows.append({
            "nalType": picture["type"], "poc": poc, "width": sps["pic_width_in_luma_samples"],
            "height": sps["pic_height_in_luma_samples"], "layout": hevc_generate.LAYOUTS[sps["chroma_format_idc"]],
            "depth": [8 + sps["bit_depth_luma_minus8"], 8 + sps["bit_depth_chroma_minus8"]], "hash": sei,
            "output": None if frame is None else dict(
                {"width": planes[0][0], "height": planes[0][1]},
                **{name: hashlib.md5(plane).hexdigest() for name, plane in zip("yuv", frame)})})
    depths = sorted({max(p["depth"]) for p in rows})
    return {
        "id": case_id(name), "file": f"cases/{case_id(name)}.hevc", "sha256": hevc_generate.sha256(data),
        "bytes": len(data), "origin": f"ITU-T H.265.1 HEVC_v1 {name} ({member}), {len(kept)} of "
                                      f"{sum(1 for a in aus if a['slices'])} pictures kept",
        "licence": LICENCE, "category": case_id(name).split("_")[0].upper(),
        "classes": ["main10" if depths[-1] > 8 else "main"],
        "fetch": {"url": pins["base"] + name, "sha256": pins["zips"][name]["sha256"], "member": member},
        "expected": {"outcome": "decode", "pictures": len(rows)},
        "ruling": "D2: Main and Main 10 decode to each picture's hash SEI and HM's output, checked against the zip",
        "pictures": rows,
    }


# -- Writing --------------------------------------------------------------------------------------------------------

def portable_reason(reason):
    """A refusal's text without the build tree's path, which HM's assertion messages carry: source.json must be the
    same bytes on any host."""
    return re.sub(r"/\S*/src/HM/source/", "HM/source/", reason)


def build_rows(pins, work):
    decoder = Decoder(hevc_build.load_pins())
    rows, excluded = [], []
    for name in sorted(pins["zips"], key=str.lower):
        try:
            rows.append(row_for(name, pins, decoder, work))
        except CorpusError as error:
            excluded.append({"zip": name, "reason": portable_reason(str(error))})
            print(f"hevc-jctvc: {name} excluded: {error}", file=sys.stderr)
    return rows, excluded


def write_corpus(out, rows, excluded, pins):
    hm = hevc_build.load_pins()["hm"]
    source = {
        "set": "nightly", "generator": "tools/conformance/hevc_jctvc_generate.py",
        "build": "tools/conformance/hevc_build.py",
        "oracle": f"{hm['version']} TAppDecoder with conformance/hevc's patches; each zip's own MD5 of the decoded YUV",
        "zips": os.path.relpath(PINS, REPO).replace(os.sep, "/"), "listing": pins["base"],
        "licences": LICENCES, "fetched": True,
        "note": "only source.json and cases.json are committed; generate.py hevc-jctvc --materialize fetches each "
                "row's zip by its pin, cuts its bitstream again and checks the result's sha256",
        "bytes": sum(r["bytes"] for r in rows), "pictures": sum(len(r["pictures"]) for r in rows),
        "excluded": excluded,
    }
    os.makedirs(out)
    for file_name, value in (("source.json", source),
                             ("cases.json", {"schemaVersion": 1, "cases": sorted(rows, key=lambda r: r["id"])})):
        with open(os.path.join(out, file_name), "w", encoding="utf-8", newline="\n") as f:
            f.write(render_json(value) + "\n")
    print(f"hevc-jctvc: {len(rows)} cases, {source['pictures']} pictures, {source['bytes']} bytes; "
          f"{len(excluded)} zips excluded")


def materialize(target, root):
    with open(os.path.join(root, CORPUS, "cases.json"), encoding="utf-8") as f:
        rows = json.load(f)["cases"]
    # ITU's server is slow for one connection: the zips are fetched FETCH_WORKERS at a time.
    with concurrent.futures.ThreadPoolExecutor(FETCH_WORKERS) as pool:
        paths = list(pool.map(lambda row: generate.fetch({"url": row["fetch"]["url"], "sha256": row["fetch"]["sha256"]}),
                              rows))
    for row, path in zip(rows, paths):
        with zipfile.ZipFile(path) as archive:
            data, _ = cut(archive.read(row["fetch"]["member"]))
        if hevc_generate.sha256(data) != row["sha256"]:
            raise CorpusError(f"{row['file']} cuts to sha256 {hevc_generate.sha256(data)}, cases.json says "
                              f"{row['sha256']}")
        destination = os.path.join(target, row["file"])
        os.makedirs(os.path.dirname(destination), exist_ok=True)
        with open(destination, "wb") as f:
            f.write(data)
    print(f"::notice::materialized {len(rows)} files of {CORPUS} into {target}")


def pin():
    with urllib.request.urlopen(LISTING, timeout=60) as response:
        listing = response.read().decode("latin-1")
    names = sorted({m for m in re.findall(r'HEVC_v1/([^"/]+\.zip)"', listing, re.IGNORECASE)}, key=str.lower)
    if not names:
        raise CorpusError("ITU's listing names no zip")
    cache = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
    os.makedirs(cache, exist_ok=True)

    def one(name):
        partial = os.path.join(cache, f".hevc-jctvc-pin-{os.getpid()}-{name}.partial")
        generate.download(LISTING + name, partial, max_time=1200)
        digest = generate.file_sha256(partial)
        size = os.path.getsize(partial)
        # generate.fetch finds the zip here by its SHA-256 and does not download it again.
        os.replace(partial, os.path.join(cache, f"{digest}.zip"))
        return name, {"sha256": digest, "bytes": size}

    with concurrent.futures.ThreadPoolExecutor(FETCH_WORKERS) as pool:
        zips = dict(sorted(pool.map(one, names), key=lambda item: item[0].lower()))
    value = {"base": LISTING, "pinned": "every zip of the listing, downloaded once; generate.fetch checks the SHA-256",
             "zips": zips}
    with open(PINS, "w", encoding="utf-8", newline="\n") as f:
        f.write(render_json(value) + "\n")
    print(f"hevc-jctvc: pinned {len(zips)} zips, {sum(z['bytes'] for z in zips.values())} bytes")


def main(argv):
    parser = argparse.ArgumentParser(prog="hevc_jctvc_generate.py", description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--out")
    mode.add_argument("--materialize", metavar="DIR")
    mode.add_argument("--pin", action="store_true")
    parser.add_argument("--root", default=DEFAULT_ROOT)
    args = parser.parse_args(argv)
    if args.pin:
        pin()
        return 0
    if args.materialize:
        materialize(args.materialize, args.root)
        return 0
    out = os.path.abspath(args.out)
    if os.path.lexists(out):
        raise CorpusError(f"out-dir exists: {out}")
    pins = load_pins()
    with tempfile.TemporaryDirectory(prefix="hevc-jctvc-") as work:
        rows, excluded = build_rows(pins, work)
        staging = os.path.join(work, "out")
        write_corpus(staging, rows, excluded, pins)
        shutil.copytree(staging, out)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv[1:]))
    except (CorpusError, OSError, ValueError, KeyError, zipfile.BadZipFile) as error:
        print(f"::error::hevc_jctvc_generate: {error}", file=sys.stderr)
        sys.exit(1)
