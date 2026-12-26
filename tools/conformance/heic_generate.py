#!/usr/bin/env python3
"""Generates the HEIC corpus conformance/heic: HEIF files around HEVC streams, each with its expected outcome under
the HEIC plan (docs/dforge/plans/2026-12-16-heic-decode.md, D5-D8, D11, D13) and the shared HEIF layer's rulings.

    heic_generate.py --out <dir>      write the corpus into <dir>, which must not exist
    heic_generate.py --probe-out <dir>
                                      write the serving probe's inputs (D16) into <dir>, which must not exist: a
                                      4032x3024 grid of 512x512 tiles and its three smaller quarters, one HM tile
                                      repeated, with probe.json
    heic_generate.py --inputs         print the repository files the generator reads (Kodak PNGs and one ICC profile,
                                      in Git LFS)

The references are hevc_build.py's: the patched HM, libde265's dec265 and libheif with heif-enc and heic_reference.
Most files are written by this generator's own box writer (avif_decode_generate.Heif) around streams HM encodes from
Kodak crops: each stream becomes an hvc1 item whose hvcC holds its parameter sets and whose data holds its other NAL
units, length-prefixed. Others are written by libheif: heif-enc from a Y4M file, and heic_reference encode for alpha
(heif-enc here reads no input format with alpha; both drive the same libheif and x265 encoder).

References, all exact (ruling 9):
  - each coded item: the MD5 of each plane (16-bit little-endian samples, cropped to the conformance window only),
    its width, height and depth, as dec265 decodes the item's hvcC and data; HM's decode must give the same samples;
  - each grid and iden item: the MD5 of each plane libheif assembles (transformations ignored, alpha as coded);
  - libheif's facts (heic_reference facts): the primary, the tiling and its tiles, the auxiliary images with their
    URNs, the depth representation, the colour it resolves, metadata blocks and the ICC size;
  - raw planes for every plane of at most 256x256 samples, under references/<id>/.
Each case records its expected outcome: {outcome: "decode"} with the colour ruling 5 resolves and the auxiliary images
D8 lists, or {outcome: "exception", exception}. Where libheif reads a file otherwise (colour, or a file it decodes
that the rulings refuse), the row carries "difference" and source.json lists it; the expected value is the ruling's."""

import argparse
import hashlib
import json
import os
import shutil
import struct
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, HERE)

import hevc_build  # noqa: E402
import hevc_generate as hg  # noqa: E402
import hevc_jctvc_generate as hj  # noqa: E402
from avif_decode_generate import Heif, box, clap_box, full_box, grid_payload, imir_box, irot_box, ispe_box  # noqa: E402
from hevc_generate import CorpusError, kodak, render_json, run  # noqa: E402

CORPUS = "heic"
ICC = os.path.join(REPO, "tests", "assets", "verification", "conformance", "icc", "cases", "profiles",
                   "compact-adobe-compat-v2.icc")
RAW_LIMIT = 256 * 256
MALFORMED = "MalformedFileException"
UNSUPPORTED = "UnsupportedFormatException"
ALPHA_HEVC = "urn:mpeg:hevc:2015:auxid:1"
ALPHA_MPEGB = "urn:mpeg:mpegB:cicp:systems:auxiliary:alpha"
DEPTH_HEVC = "urn:mpeg:hevc:2015:auxid:2"
DEPTH_MPEGB = "urn:mpeg:mpegB:cicp:systems:auxiliary:depth"
GAIN_MAP = "urn:com:apple:photo:2020:aux:hdrgainmap"
COLOUR_WARNING = "heif.colour-unspecified"
LICENCES = {
    "Kodak-unrestricted": "the Kodak Lossless True Color Image Suite, released by the Eastman Kodak Company for "
                          "unrestricted usage",
    "generated": "written by this generator from its own patterns (the repository's licence)",
}
REXT = dict(config="rext")
# HM asks for a target bit rate whenever it writes a VUI (it does not turn rate control on).
VUI_FULL = ["--VuiParametersPresent=1", "--TargetBitrate=1000000", "--VideoSignalTypePresent=1", "--VideoFullRange=1"]
VUI_LIMITED = ["--VuiParametersPresent=1", "--TargetBitrate=1000000", "--VideoSignalTypePresent=1", "--VideoFullRange=0"]
VUI_COLOUR = VUI_FULL + ["--ColourDescriptionPresent=1", "--ColourPrimaries=9", "--TransferCharacteristics=16",
                         "--MatrixCoefficients=9"]


def stream(name, source, size, options=(), **kwargs):
    return hg.case(name, "heic", source, size, list(options), **kwargs)


def tile(n, alpha=False):
    x, y = (n % 2) * 64, (n // 2) * 64
    if alpha:
        return stream(f"alpha-tile-{n}", kodak("kodim19", 200 + x, 300 + y), (64, 64), VUI_FULL + hg.REXT_OFF,
                      layout="400", **REXT)
    return stream(f"tile-{n}", kodak("kodim23", 200 + x, 100 + y), (64, 64))


# Every HM stream the cases use, by name.
STREAMS = {s["id"]: s for s in [
    stream("colour", kodak("kodim23", 300, 150), (128, 96)),
    stream("colour-10bit", kodak("kodim05", 300, 150), (128, 96), config="main10", depth=(10, 10)),
    stream("colour-vui", kodak("kodim07", 300, 150), (128, 96), VUI_COLOUR),
    stream("alpha", kodak("kodim19", 300, 150), (128, 96), VUI_FULL + hg.REXT_OFF, layout="400", **REXT),
    stream("alpha-limited", kodak("kodim19", 300, 150), (128, 96), VUI_LIMITED + hg.REXT_OFF, layout="400", **REXT),
    stream("alpha-420", kodak("kodim19", 300, 150), (128, 96), VUI_FULL),
    stream("alpha-10bit", kodak("kodim19", 300, 150), (128, 96), VUI_FULL + hg.REXT_OFF, layout="400",
           depth=(10, 10), **REXT),
    stream("alpha-small", kodak("kodim19", 300, 150), (64, 48), VUI_FULL + hg.REXT_OFF, layout="400", **REXT),
    stream("depth", kodak("kodim13", 100, 100), (64, 48), VUI_FULL + hg.REXT_OFF, layout="400", **REXT),
    stream("depth-10bit", kodak("kodim13", 100, 100), (64, 48), VUI_FULL + hg.REXT_OFF, layout="400", depth=(10, 10),
           **REXT),
    stream("gain-map", kodak("kodim15", 100, 100), (64, 48), VUI_FULL + hg.REXT_OFF, layout="400", **REXT),
    stream("format-422", kodak("kodim23", 300, 150), (64, 64), hg.REXT_OFF, layout="422", **REXT),
    *[tile(n) for n in range(4)],
    *[tile(n, alpha=True) for n in range(4)],
]}
P_SLICE_SOURCE = (kodak("kodim23", 300, 150), (64, 64))


# -- Items ----------------------------------------------------------------------------------------------------------

class Coded:
    """An HEVC stream as an hvc1 item: its hvcC payload, its item data and what decoding it gives."""

    def __init__(self, name, annexb):
        self.name = name
        units = [p for _, p in hj.nal_units(annexb)]
        self.parameter_sets = [p for p in units if 32 <= (p[0] >> 1) & 63 <= 34]
        self.data_units = [p for p in units if not 32 <= (p[0] >> 1) & 63 <= 37]
        self.hvcc = hvcc_payload(self.parameter_sets)
        self.payload = b"".join(len(p).to_bytes(4, "big") + p for p in self.data_units)
        sps = hj.parse_sps(hg.unescape(next(p for p in self.parameter_sets if (p[0] >> 1) & 63 == 33)[2:]))
        self.width, self.height = hg.output_planes(sps)[0][:2]
        self.decoded = None

    def annexb(self):
        return b"".join(b"\x00\x00\x00\x01" + p for p in self.parameter_sets + self.data_units)


def hvcc_payload(parameter_sets, arrays=(32, 33, 34)):
    """The HEVCDecoderConfigurationRecord of ISO/IEC 14496-15 8.3.3 for the parameter sets, in arrays of the types
    listed."""
    sps_nal = next(p for p in parameter_sets if (p[0] >> 1) & 63 == 33)
    rbsp = hg.unescape(sps_nal[2:])
    sps = hj.parse_sps(rbsp)
    sub_layers, nested = ((rbsp[0] >> 1) & 7) + 1, rbsp[0] & 1
    record = bytes([1]) + rbsp[1:13]  # general profile space .. general_level_idc, as the SPS codes them
    record += struct.pack(">HBBBBHB", 0xF000, 0xFC, 0xFC | sps["chroma_format_idc"],
                          0xF8 | sps["bit_depth_luma_minus8"], 0xF8 | sps["bit_depth_chroma_minus8"], 0,
                          (sub_layers << 3) | (nested << 2) | 3)
    present = [t for t in arrays if any((p[0] >> 1) & 63 == t for p in parameter_sets)]
    record += bytes([len(present)])
    for nal_type in present:
        nals = [p for p in parameter_sets if (p[0] >> 1) & 63 == nal_type]
        record += bytes([0x80 | nal_type]) + struct.pack(">H", len(nals))
        for nal in nals:
            record += struct.pack(">H", len(nal)) + nal
    return record


def hvcc_box(payload):
    return box("hvcC", payload)


def auxc_box(urn, subtype=b""):
    return full_box("auxC", 0, 0, urn.encode() + b"\0" + subtype)


def nclx_box(primaries, transfer, matrix, full):
    return box("colr", b"nclx" + struct.pack(">HHHB", primaries, transfer, matrix, 0x80 if full else 0))


def icc_box(profile):
    return box("colr", b"prof" + profile)


def element_bits(sign, exponent, mantissa, length):
    """One depth representation element (H.265 F.14.3.6): sign, 7-bit exponent, mantissa length - 1, mantissa."""
    return f"{sign:01b}{exponent:07b}{length - 1:05b}" + (format(mantissa, f"0{length}b") if length else "")


def element_value(sign, exponent, mantissa, length):
    value = 2.0 ** (exponent - 31) * (1 + mantissa / 2.0 ** length) if exponent else 2.0 ** -(30 + length) * mantissa
    return -value if sign else value


# z_near 0.5, z_far 3.0, d_min 0.25, d_max 12.5, uniform inverse Z, reference view 0.
DEPTH_ELEMENTS = {"z_near": (0, 30, 0, 1), "z_far": (0, 32, 1, 1), "d_min": (0, 29, 0, 1), "d_max": (0, 34, 9, 4)}


def depth_subtype():
    """auxC subtype bytes holding a depth representation information SEI as libheif reads them
    (decode_hevc_aux_sei_messages): a 32-bit length, then the SEI NAL unit with a 32-bit size."""
    bits = "1111" + hg.ue_bits(0) + hg.ue_bits(0)
    for name in ("z_near", "z_far", "d_min", "d_max"):
        bits += element_bits(*DEPTH_ELEMENTS[name])
    bits += "1" + "0" * (-(len(bits) + 1) % 8)
    payload = hg.from_bits(bits)
    nal = bytes([39 << 1, 1, 177, len(payload)]) + payload
    if b"\x00\x00" in nal:
        raise CorpusError("the depth SEI needs emulation prevention, which libheif does not undo")
    return struct.pack(">II", 4 + len(nal), len(nal)) + nal


def depth_representation():
    values = {name: element_value(*DEPTH_ELEMENTS[name]) for name in DEPTH_ELEMENTS}
    return {"type": 0, "disparityReferenceView": 0, "zNear": values["z_near"], "zFar": values["z_far"],
            "dMin": values["d_min"], "dMax": values["d_max"]}


def exif_payload():
    tiff = b"MM\x00\x2a\x00\x00\x00\x08" + struct.pack(">H", 1) + struct.pack(">HHII", 0x0112, 3, 1, 1 << 16)
    tiff += struct.pack(">I", 0)
    return struct.pack(">I", 0) + tiff


XMP = (b'<?xpacket begin="" id="W5M0MpCehiHzreSzNTczkc9d"?><x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF '
       b'xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"><rdf:Description rdf:about="" '
       b'xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:format>image/heic</dc:format></rdf:Description></rdf:RDF>'
       b'</x:xmpmeta><?xpacket end="r"?>')


class File:
    """A HEIF file being built: items with properties and references, written by avif_decode_generate.Heif."""

    def __init__(self):
        self.heif = Heif()
        self.heif.major, self.heif.minor, self.heif.compatible = "heic", 0, ["mif1", "heic"]
        self.coded = {}

    def add(self, kind, payload=b"", props=(), hidden=False, name=""):
        item = len(self.heif.items) + 1
        self.heif.items[item] = {"type": kind, "name": name, "hidden": hidden, "payload": payload,
                                 "props": list(props)}
        return item

    def add_coded(self, coded, extra=(), hidden=False, hvcc=None, ispe=True):
        props = [(hvcc_box(coded.hvcc if hvcc is None else hvcc), True)]
        if ispe:
            props.append((ispe_box(coded.width, coded.height), False))
        item = self.add("hvc1", coded.payload, props + list(extra), hidden)
        self.coded[item] = coded
        return item

    def add_grid(self, tiles, rows, columns, width, height, extra=()):
        item = self.add("grid", grid_payload(rows, columns, width, height),
                        [(ispe_box(width, height), False)] + list(extra))
        self.heif.refs.append(("dimg", item, list(tiles)))
        return item

    def ref(self, kind, source, targets):
        self.heif.refs.append((kind, source, list(targets)))

    def aux(self, item, master, urn, subtype=b""):
        self.heif.items[item]["props"].append((auxc_box(urn, subtype), True))
        self.ref("auxl", item, [master])

    def write(self, primary):
        self.heif.primary = primary
        return self.heif.write()


# -- Decoding the references ----------------------------------------------------------------------------------------

def trace_sps(text):
    sections = hg.parse_trace_sections(text)
    sps = next((values for kind, values in sections if kind == "sps"), None)
    if sps is None:
        raise CorpusError("HM's trace holds no SPS")
    record = {}
    for name, _, value in sps:
        record.setdefault(name, value)
    return record


class Tools:
    def __init__(self):
        self.hevc = hg.Tools(hevc_build.load_pins())
        pins = self.hevc.pins
        self.reference = hevc_build.tool_path("heic_reference", pins)
        self.heif_enc = hevc_build.tool_path("heif-enc", pins)

    def decode(self, coded, work):
        """{width, height, depth, layout, vui, planes: {y,u,v: md5}, raw: [bytes]}: dec265's decode of the item,
        which must equal HM's; the SPS's VUI as HM's trace reads it."""
        path = os.path.join(work, "item.hevc")
        with open(path, "wb") as f:
            f.write(coded.annexb())
        trace, out = os.path.join(work, "trace.txt"), os.path.join(work, "hm.yuv")
        result = run([self.hevc.decoder, "-b", path, "-o", out, "-d", 0],
                     env=dict(os.environ, DARKRAISE_HM_TRACE=trace))
        lines = hj.poc_lines(result.stdout)
        if len(lines) != 1:
            raise CorpusError(f"{coded.name}: HM decoded {len(lines)} pictures from one item")
        if lines[0][1] and lines[0][2][-1] != "(OK)":
            raise CorpusError(f"{coded.name}: HM's hash check failed")
        with open(trace, encoding="utf-8", errors="replace") as f:
            sps = trace_sps(f.read())
        planes = hg.output_planes(sps)
        with open(out, "rb") as f:
            hm = hg.split_output(f.read(), planes, per_plane=False, pictures=1)[0]
        out265 = os.path.join(work, "dec265.yuv")
        run([self.hevc.dec265, "-q", "-c", "-t", 0, "-o", out265, path])
        with open(out265, "rb") as f:
            de265 = hg.split_output(f.read(), planes, per_plane=True, pictures=1)[0]
        if hm != de265:
            raise CorpusError(f"{coded.name}: dec265's output differs from HM's")
        vui = {name: sps[name] for name in ("vui_parameters_present_flag", "video_full_range_flag",
                                            "colour_description_present_flag", "colour_primaries",
                                            "transfer_characteristics", "matrix_coeffs") if name in sps}
        return {"width": planes[0][0], "height": planes[0][1], "layout": hg.LAYOUTS[sps["chroma_format_idc"]],
                "depth": [planes[0][2], planes[1][2] if len(planes) > 1 else planes[0][2]], "vui": vui,
                "planes": {c: hashlib.md5(p).hexdigest() for c, p in zip("yuv", de265)}, "raw": de265}

    def facts(self, path, work):
        """heic_reference's facts with each plane's MD5 and raw bytes, or {"error", "stage"}."""
        out = os.path.join(work, "facts")
        shutil.rmtree(out, ignore_errors=True)
        os.makedirs(out)
        result = run([self.reference, "facts", path, out], check=False)
        if result.returncode not in (0, 3):
            raise CorpusError(f"heic_reference exited {result.returncode}: {result.stderr.strip()[-400:]}")
        facts = json.loads(result.stdout)
        images = [facts["image"]] + [a["image"] for a in facts.get("auxiliary", [])] if "image" in facts else []
        for image in images:
            for plane in image["planes"]:
                with open(os.path.join(out, plane.pop("file")), "rb") as f:
                    raw = f.read()
                plane["md5"] = hashlib.md5(raw).hexdigest()
                plane["raw"] = raw
        return facts

    def encode(self, args, work):
        run([self.reference, "encode", *args])

    def encode_stream(self, spec, work):
        data = self.hevc.encode(spec, work)
        return data


def p_slice_stream(tools, work):
    """A picture coded with P slices only: the second picture of HM's low-delay P encode of two frames."""
    source, (width, height) = P_SLICE_SOURCE
    rgb = hg.source_rgb(source, width, height)
    yuv = os.path.join(work, "p.yuv")
    frame = hg.yuv_file(rgb, width, height, "420", 8, 8)
    shifted = hg.yuv_file([row[3:] + row[:3] for row in rgb], width, height, "420", 8, 8)
    with open(yuv, "wb") as f:
        f.write(frame + shifted)
    out = os.path.join(work, "p.hevc")
    run([tools.hevc.encoder, "-c", os.path.join(tools.hevc.cfg, "encoder_lowdelay_P_main.cfg"), "-i", yuv,
         "-wdt", width, "-hgt", height, "-fr", 1, "-f", 2, "-q", 30, "--SEIDecodedPictureHash=1", "-b", out,
         "-o", "/dev/null"])
    with open(out, "rb") as f:
        data = f.read()
    units, aus = hj.analyse(data)
    pictures = [au for au in aus if au["slices"]]
    if len(pictures) != 2 or set(pictures[1]["slices"]) != {1}:
        raise CorpusError(f"HM's low-delay P encode gave slice types {[a['slices'] for a in pictures]}")
    keep = [i for i, t in pictures[1]["nals"] if t < 32 or t == 40]
    params = [i for au in aus for i, t in au["nals"] if 32 <= t <= 34]
    return b"".join(b"\x00\x00\x00\x01" + units[i][1] for i in params + keep)


# -- Cases ----------------------------------------------------------------------------------------------------------

def decode_case(case_id, classes, file, primary, ruling, aux=(), colr=None, origin=None, licence="Kodak-unrestricted"):
    return {"id": case_id, "classes": list(classes), "file": file, "primary": primary, "ruling": ruling,
            "expected": {"outcome": "decode"}, "aux": list(aux), "colr": colr, "origin": origin, "licence": licence}


def refused(case_id, classes, file, primary, exception, ruling, origin=None):
    return {"id": case_id, "classes": list(classes), "file": file, "primary": primary, "ruling": ruling,
            "expected": {"outcome": "exception", "exception": exception}, "aux": [], "colr": None, "origin": origin,
            "licence": "Kodak-unrestricted"}


def single(coded, extra=(), name="colour"):
    f = File()
    return f, f.add_coded(coded[name], extra)


def with_aux(coded, aux_name, urn, subtype=b"", colour_extra=(), aux_extra=(), colour="colour"):
    f = File()
    colour_item = f.add_coded(coded[colour], colour_extra)
    aux_item = f.add_coded(coded[aux_name], aux_extra)
    f.aux(aux_item, colour_item, urn, subtype)
    return f, colour_item, aux_item


def grid_file(coded, alpha=False, reverse=False, tile_extra=None, count=4):
    f = File()
    tiles = [f.add_coded(coded[f"tile-{n}"], hidden=True,
                         extra=(tile_extra if tile_extra and n == 0 else ())) for n in range(4)]
    listed = list(reversed(tiles)) if reverse else tiles
    grid = f.add_grid(listed[:count], 2, 2, 120, 100)
    alpha_grid = None
    if alpha:
        alpha_tiles = [f.add_coded(coded[f"alpha-tile-{n}"], hidden=True) for n in range(4)]
        alpha_grid = f.add_grid(alpha_tiles, 2, 2, 120, 100)
        f.aux(alpha_grid, grid, ALPHA_HEVC)
    return f, grid, alpha_grid


TRANSFORM_CLAP = (100, 1, 80, 1, -2, 1, 2, 1)


def cases(coded, p_slice):
    """[case] built by this generator's box writer; each case has its File, primary and expected outcome."""
    out = []

    def add(case):
        out.append(case)

    f, item = single(coded)
    add(decode_case("single-8bit", ["single", "colour-default"], f, item,
                    "D6: one hvc1 item; ruling 5's default colour (no colr, no VUI)"))
    f, item = single(coded, name="colour-10bit")
    add(decode_case("single-10bit", ["single", "main10", "colour-default"], f, item, "D2: Main 10"))
    f, item = single(coded, name="colour-vui")
    add(decode_case("colour-vui", ["single", "colour-vui"], f, item, "D5: the SPS VUI's colour description"))
    nclx = (1, 13, 1, True)
    f, item = single(coded, [(nclx_box(*nclx), False)], name="colour-vui")
    add(decode_case("colour-nclx", ["single", "colour-nclx"], f, item, "D5: a colr nclx wins over the VUI",
                    colr=nclx))
    with open(ICC, "rb") as icc:
        profile = icc.read()
    f, item = single(coded, [(icc_box(profile), False)])
    add(decode_case("icc", ["single", "icc", "colour-default"], f, item, "D9: the colr ICC profile is reported"))
    f, item = single(coded)
    exif = f.add("Exif", exif_payload())
    f.ref("cdsc", exif, [item])
    add(decode_case("exif", ["single", "exif", "colour-default"], f, item, "D9: an Exif item describing the primary"))
    f, item = single(coded)
    xmp = f.add("mime", XMP, name="XMP\0application/rdf+xml")
    f.ref("cdsc", xmp, [item])
    add(decode_case("xmp", ["single", "xmp", "colour-default"], f, item, "D9: an XMP item describing the primary"))

    f, grid, _ = grid_file(coded)
    add(decode_case("grid-partial", ["grid", "grid-partial", "colour-default"], f, grid,
                    "ruling 6: a 2x2 grid of 64x64 tiles cropped to 120x100"))
    f, grid, _ = grid_file(coded, reverse=True)
    add(decode_case("grid-reversed", ["grid", "grid-reversed", "colour-default"], f, grid,
                    "ruling 14: dimg lists the tiles in reverse item order, the order they are placed in"))
    f = File()
    source = f.add_coded(coded["colour"], hidden=True)
    iden = f.add("iden", b"", [(ispe_box(coded["colour"].width, coded["colour"].height), False)])
    f.ref("dimg", iden, [source])
    add(decode_case("iden", ["iden", "colour-default"], f, iden, "ruling 6: an iden item over one coded item"))

    f, colour, alpha = with_aux(coded, "alpha", ALPHA_HEVC)
    add(decode_case("alpha", ["alpha", "alpha-400", "colour-default"], f, colour, "D7: 4:0:0 alpha, full range",
                    aux=[alpha]))
    f, colour, alpha = with_aux(coded, "alpha", ALPHA_MPEGB)
    add(decode_case("alpha-mpegb", ["alpha", "alpha-400", "alpha-mpegb", "colour-default"], f, colour,
                    "ruling 3: the MPEG-B alpha URN", aux=[alpha]))
    f, colour, alpha = with_aux(coded, "alpha-420", ALPHA_HEVC)
    add(decode_case("alpha-420", ["alpha", "colour-default"], f, colour, "D7: alpha coded as 4:2:0, luma used",
                    aux=[alpha]))
    f, colour, alpha = with_aux(coded, "alpha-limited", ALPHA_HEVC)
    add(decode_case("alpha-limited", ["alpha", "alpha-400", "alpha-limited", "colour-default"], f, colour,
                    "ruling 8: limited-range alpha is rescaled; references are the planes before", aux=[alpha]))
    f, colour, alpha = with_aux(coded, "alpha", ALPHA_HEVC)
    f.ref("prem", colour, [alpha])
    add(decode_case("alpha-prem", ["alpha", "alpha-400", "alpha-prem", "colour-default"], f, colour,
                    "D7: premultiplied alpha (prem)", aux=[alpha]))
    f, grid, alpha_grid = grid_file(coded, alpha=True)
    add(decode_case("alpha-grid", ["alpha", "alpha-400", "alpha-grid", "grid", "grid-partial", "colour-default"], f,
                    grid, "D7: a grid's alpha is a grid of 4:0:0 tiles", aux=[alpha_grid]))
    f, colour, alpha = with_aux(coded, "alpha", ALPHA_HEVC, colour_extra=[(irot_box(1), True)])
    add(decode_case("alpha-transforms-inherited", ["alpha", "alpha-400", "irot", "colour-default"], f, colour,
                    "ruling 17: alpha without transforms takes its colour item's", aux=[alpha]))

    f, colour, depth = with_aux(coded, "depth", DEPTH_HEVC, depth_subtype())
    add(decode_case("depth-sei", ["depth", "depth-sei", "colour-default"], f, colour,
                    "D8: a depth map with its depth representation information SEI in auxC", aux=[depth]))
    f, colour, depth = with_aux(coded, "depth", DEPTH_HEVC)
    add(decode_case("depth", ["depth", "colour-default"], f, colour, "D8: a depth map without SEI", aux=[depth]))
    f, colour, depth = with_aux(coded, "depth-10bit", DEPTH_HEVC, depth_subtype())
    add(decode_case("depth-10bit", ["depth", "depth-sei", "depth-10bit", "colour-default"], f, colour,
                    "D8: a 10-bit depth map, delivered as its coded values", aux=[depth]))
    f, colour, depth = with_aux(coded, "depth", DEPTH_MPEGB)
    add(decode_case("depth-mpegb", ["depth", "depth-mpegb", "colour-default"], f, colour,
                    "D8: the MPEG-B depth URN", aux=[depth]))
    f, colour, depth = with_aux(coded, "depth", DEPTH_HEVC, depth_subtype(),
                                aux_extra=[(clap_box((48, 1, 40, 1, 0, 1, 0, 1)), True), (irot_box(1), True)])
    add(decode_case("depth-transforms", ["depth", "depth-sei", "aux-transforms", "colour-default"], f, colour,
                    "D8: a depth map's own clap and irot are reported, not applied", aux=[depth]))
    f, colour, other = with_aux(coded, "gain-map", GAIN_MAP)
    add(decode_case("aux-other", ["aux-other", "colour-default"], f, colour,
                    "D8: Apple's gain map URN is Other, unchanged", aux=[other]))
    f, colour, alpha = with_aux(coded, "alpha", ALPHA_HEVC)
    depth = f.add_coded(coded["depth"])
    f.aux(depth, colour, DEPTH_HEVC, depth_subtype())
    add(decode_case("alpha-depth", ["alpha", "alpha-400", "depth", "depth-sei", "colour-default"], f, colour,
                    "D8: alpha and depth of one image", aux=[alpha, depth]))

    f, item = single(coded, [(clap_box(TRANSFORM_CLAP), True)])
    add(decode_case("clap", ["clap", "colour-default"], f, item, "ruling 7: clap applied after conversion"))
    f, item = single(coded, [(irot_box(1), True)])
    add(decode_case("irot", ["irot", "colour-default"], f, item, "ruling 7: irot reported as orientation"))
    f, item = single(coded, [(imir_box(1), True)])
    add(decode_case("imir", ["imir", "colour-default"], f, item, "ruling 7: imir reported as orientation"))
    f, item = single(coded, [(clap_box(TRANSFORM_CLAP), True), (irot_box(3), True), (imir_box(0), True)])
    add(decode_case("transforms", ["clap", "irot", "imir", "transforms", "colour-default"], f, item,
                    "ruling 7: clap, irot and imir in MIAF's order"))
    f, item = single(coded, [(irot_box(1), True), (clap_box(TRANSFORM_CLAP), True)])
    add(refused("transforms-out-of-order", ["transform-order", "unsupported"], f, item, UNSUPPORTED,
                "ruling 7: transforms in an order other than MIAF's (clap, irot, imir)"))

    f, colour, alpha = with_aux(coded, "alpha", ALPHA_HEVC, colour_extra=[(irot_box(1), True)],
                                aux_extra=[(irot_box(2), True)])
    add(refused("alpha-transforms-differ", ["alpha", "unsupported"], f, colour, UNSUPPORTED,
                "ruling 17: alpha with transforms of its own other than its colour item's"))
    f, colour, alpha = with_aux(coded, "alpha-small", ALPHA_HEVC)
    add(refused("alpha-size", ["alpha", "unsupported"], f, colour, UNSUPPORTED,
                "ruling 17: alpha of another size than its colour item"))
    f, colour, alpha = with_aux(coded, "alpha-10bit", ALPHA_HEVC)
    add(refused("alpha-depth-differs", ["alpha", "unsupported"], f, colour, UNSUPPORTED,
                "ruling 17: alpha of another bit depth than its colour item"))
    f, grid, _ = grid_file(coded, tile_extra=[(irot_box(1), True)])
    add(refused("grid-tile-transform", ["grid", "unsupported"], f, grid, UNSUPPORTED,
                "ruling 11: transforms on a grid tile"))
    f, item = single(coded, [(box("lhvC", b"\x01" + b"\x00" * 8), True)])
    add(refused("essential-lhvc", ["unsupported"], f, item, UNSUPPORTED,
                "ruling 18: an essential property (lhvC) the codec does not understand"))
    f, item = single(coded, name="format-422")
    add(refused("format-422", ["unsupported"], f, item, UNSUPPORTED, "D2: 4:2:2"))

    f = File()
    item = f.add("hvc1", coded["colour"].payload, [(ispe_box(128, 96), False)])
    add(refused("no-hvcc", ["malformed"], f, item, MALFORMED, "D6: an hvc1 item without hvcC"))
    f = File()
    item = f.add_coded(coded["colour"], hvcc=coded["colour"].hvcc[:10])
    add(refused("hvcc-truncated", ["malformed"], f, item, MALFORMED, "D6: an hvcC shorter than its record"))
    f = File()
    item = f.add_coded(coded["colour"], hvcc=hvcc_payload(coded["colour"].parameter_sets, arrays=(32, 34)))
    add(refused("hvcc-no-sps", ["malformed"], f, item, MALFORMED, "D6: an hvcC without an SPS"))
    f = File()
    truncated = coded["colour"].payload[:len(coded["colour"].payload) // 2]
    item = f.add("hvc1", truncated, [(hvcc_box(coded["colour"].hvcc), True), (ispe_box(128, 96), False)])
    add(refused("data-truncated", ["malformed"], f, item, MALFORMED,
                "D11: a NAL unit length that runs past the item's data"))
    p = Coded("p-slice", p_slice)
    f = File()
    item = f.add_coded(p)
    add(refused("p-slice", ["malformed"], f, item, MALFORMED, "D2: a non-intra slice in an image item"))
    f, grid, _ = grid_file(coded, count=3)
    add(refused("grid-tile-count", ["grid", "malformed"], f, grid, MALFORMED,
                "ruling 6: a grid naming fewer tiles than rows x columns"))
    f = File()
    first = f.add("iden", b"", [(ispe_box(128, 96), False)])
    second = f.add("iden", b"", [(ispe_box(128, 96), False)])
    f.ref("dimg", first, [second])
    f.ref("dimg", second, [first])
    add(refused("iden-cycle", ["iden", "malformed"], f, first, MALFORMED, "ruling 6: a derivation cycle"))
    return out


# -- libheif-written files ------------------------------------------------------------------------------------------

def libheif_files(tools, work):
    """[(case id, classes, bytes, ruling, origin, licence)] that libheif writes."""
    source = kodak("kodim23", 300, 150)
    width, height = 128, 96
    rgb = hg.source_rgb(source, width, height)
    rgba = bytearray()
    for y in range(height):
        row = rgb[y]
        for x in range(width):
            rgba += bytes(row[3 * x:3 * x + 3]) + bytes([min(255, (x * 2 + y) & 255)])
    raw = os.path.join(work, "in.rgba")
    with open(raw, "wb") as f:
        f.write(rgba)
    out = []
    for case_id, extra, ruling in (
            ("libheif-alpha", [], "D7: libheif writes alpha as a 4:0:0 auxiliary item"),
            ("libheif-alpha-prem", ["--premultiplied"], "D7: libheif's premultiplied alpha")):
        path = os.path.join(work, f"{case_id}.heic")
        tools.encode([raw, str(width), str(height), "60", path, *extra], work)
        with open(path, "rb") as f:
            out.append((case_id, ["libheif", "alpha", "alpha-400"] + (["alpha-prem"] if extra else []), f.read(),
                        ruling, f"heic_reference encode (libheif and x265) of kodim23.png at 300,150 with a "
                                f"gradient alpha", "Kodak-unrestricted"))
    y4m = os.path.join(work, "in.y4m")
    frame = hg.yuv_file(rgb, width, height, "420", 8, 8)
    with open(y4m, "wb") as f:
        f.write(f"YUV4MPEG2 W{width} H{height} F25:1 Ip A0:0 C420jpeg\nFRAME\n".encode() + frame)
    path = os.path.join(work, "heif-enc.heic")
    run([tools.heif_enc, "-q", 60, "-o", path, y4m])
    with open(path, "rb") as f:
        out.append(("heif-enc", ["libheif", "heif-enc", "single", "colour-nclx"], f.read(),
                    "D6: a file heif-enc writes from a Y4M picture", "heif-enc of kodim23.png at 300,150 as Y4M",
                    "Kodak-unrestricted"))
    return out


# -- Rows -----------------------------------------------------------------------------------------------------------

def aux_kind(urn):
    if urn in (ALPHA_HEVC, ALPHA_MPEGB):
        return "Alpha"
    if urn in (DEPTH_HEVC, DEPTH_MPEGB):
        return "Depth"
    return "Other"


def resolve_colour(colr, vui):
    """Ruling 5 and D5: a colr nclx, else the VUI's colour description, else BT.601 with the VUI's range (limited
    when there is no VUI) and unspecified primaries and transfer, with the warning."""
    if colr:
        primaries, transfer, matrix, full = colr
        return {"primaries": primaries, "transfer": transfer, "matrix": matrix, "fullRange": full, "source": "colr"}
    full = bool(vui.get("video_full_range_flag", 0))
    if vui.get("colour_description_present_flag"):
        return {"primaries": vui["colour_primaries"], "transfer": vui["transfer_characteristics"],
                "matrix": vui["matrix_coeffs"], "fullRange": full, "source": "vui"}
    return {"primaries": 2, "transfer": 2, "matrix": 6, "fullRange": full, "source": "default",
            "warning": COLOUR_WARNING}


def libheif_colour(facts):
    colour = facts["image"]["colour"]
    nclx = colour["handle"] or colour["image"]
    if nclx is None:
        return None
    return {"primaries": nclx["primaries"], "transfer": nclx["transfer"], "matrix": nclx["matrix"],
            "fullRange": nclx["full_range"], "source": "colr" if colour["handle"] else "decoded image"}


def planes_row(image, prefix):
    """{channel: {width, height, depth, md5, raw}} of a libheif image; raw names the file a plane of at most
    RAW_LIMIT samples is written to."""
    out = {}
    for plane in image["planes"]:
        entry = {"width": plane["width"], "height": plane["height"], "depth": plane["depth"], "md5": plane["md5"]}
        if plane["width"] * plane["height"] <= RAW_LIMIT:
            entry["raw"] = f"{prefix}-{plane['channel']}.raw"
        out[plane["channel"]] = entry
    return out


def strip_raw(facts):
    out = json.loads(json.dumps(facts, default=lambda value: None))
    for image in [out.get("image")] + [a["image"] for a in out.get("auxiliary", [])]:
        if image:
            image["planes"] = [{k: v for k, v in p.items() if k != "raw"} for p in image["planes"]]
    return out


def file_coded_items(data):
    """{item: Coded} of every hvc1 item of a file another writer made."""
    heif = Heif.read(data)
    out = {}
    for item, entry in heif.items.items():
        if entry["type"] != "hvc1":
            continue
        hvcc = next((p for p, _ in entry["props"] if p[4:8] == b"hvcC"), None)
        if hvcc is None:
            continue
        try:
            out[item] = coded_of_item(hvcc, entry["payload"], item)
        except (IndexError, struct.error, StopIteration, CorpusError):
            continue  # a malformed case's broken hvcC or data: nothing to decode
    return heif, out


def coded_of_item(hvcc, body, item):
    """The Coded stream of an item's hvcC box and data, as an Annex B stream would carry it."""
    payload, at, nals = hvcc[8:], 23, []
    for _ in range(payload[22]):
        count = struct.unpack_from(">H", payload, at + 1)[0]
        at += 3
        for _ in range(count):
            length = struct.unpack_from(">H", payload, at)[0]
            nals.append(payload[at + 2:at + 2 + length])
            at += 2 + length
    data_nals, pos = [], 0
    while pos + 4 <= len(body):
        length = struct.unpack_from(">I", body, pos)[0]
        data_nals.append(body[pos + 4:pos + 4 + length])
        pos += 4 + length
    annexb = b"".join(b"\x00\x00\x00\x01" + n for n in nals + data_nals)
    return Coded(f"item-{item}", annexb)


def build_row(tools, case, data, files, work):
    """The cases.json row of a case: item planes from dec265, libheif's facts and assembled planes, the expected
    colour and auxiliary images."""
    path = os.path.join(work, "case.heic")
    with open(path, "wb") as f:
        f.write(data)
    raw_dir = f"references/{case['id']}"
    heif, coded = file_coded_items(data)
    items = []
    decoded = {}
    decodable = case["expected"]["outcome"] == "decode"
    for item, c in sorted(coded.items()):
        try:
            decoded[item] = tools.decode(c, work)
        except CorpusError as error:
            if decodable:
                raise
            items.append({"item": item, "error": str(error)})
            continue
        d = decoded[item]
        entry = {"item": item, "width": d["width"], "height": d["height"], "layout": d["layout"], "depth": d["depth"],
                 "planes": d["planes"]}
        if d["width"] * d["height"] <= RAW_LIMIT:
            entry["raw"] = []
            for channel, plane in zip("yuv", d["raw"]):
                name = f"item-{item}-{channel}.raw"
                files[f"{raw_dir}/{name}"] = plane
                entry["raw"].append(name)
        items.append(entry)
    facts = tools.facts(path, work)
    row = {"id": case["id"], "file": f"cases/{case['id']}.heic", "sha256": hg.sha256(data), "bytes": len(data),
           "origin": case.get("origin") or "this generator's box writer around HM-18.0 streams of Kodak crops",
           "licence": case["licence"], "classes": case["classes"], "primary": case["primary"],
           "expected": case["expected"], "ruling": case["ruling"], "items": items}
    differences = []
    if "error" in facts:
        if decodable:
            raise CorpusError(f"{case['id']}: libheif refuses a file the rulings decode: {facts['error']}")
        row["libheif"] = facts
        return row
    if not decodable:
        differences.append(f"libheif decodes it; the rulings refuse it with {case['expected']['exception']}")
    row["libheif"] = strip_raw(facts)
    assembled = []
    images = [facts["image"]] + [a["image"] for a in facts["auxiliary"]]
    for image in images:
        kind = heif.items.get(image["id"], {}).get("type")
        row_image = planes_row(image, f"assembled-{image['id']}")
        if kind in ("grid", "iden"):
            for channel, entry in row_image.items():
                if "raw" in entry:
                    files[f"{raw_dir}/{entry['raw']}"] = next(p["raw"] for p in image["planes"]
                                                              if p["channel"] == channel)
            assembled.append({"item": image["id"], "type": kind, "planes": row_image})
        elif kind == "hvc1" and image["id"] in decoded:
            mine = decoded[image["id"]]["planes"]
            theirs = {c: e["md5"] for c, e in row_image.items() if c in "yuv"}
            if theirs != {c: m for c, m in mine.items() if c in theirs}:
                raise CorpusError(f"{case['id']}: libheif's planes of item {image['id']} differ from dec265's")
    row["assembled"] = assembled
    if not decodable:
        row["difference"] = "; ".join(differences)
        return row

    colour_item = first_coded(heif, case["primary"])
    row["colour"] = resolve_colour(case.get("colr") or colr_of(heif, case["primary"]), decoded[colour_item]["vui"])
    theirs = libheif_colour(facts)
    mine = {k: row["colour"][k] for k in ("primaries", "transfer", "matrix", "fullRange")}
    if theirs is None or {k: theirs[k] for k in mine} != mine:
        differences.append(f"libheif resolves colour as {theirs}; ruling 5 gives {mine}")
    auxiliary = []
    by_id = {a["image"]["id"]: a for a in facts["auxiliary"]}
    depth_facts = {d["id"]: d["representation"] for d in facts["depth"]}
    for aux in sorted(heif.sources("auxl", case["primary"])):
        auxc = next(p for p, _ in heif.items[aux]["props"] if p[4:8] == b"auxC")
        urn = auxc[12:].split(b"\0", 1)[0].decode()
        size = next(p for p, _ in heif.items[aux]["props"] if p[4:8] == b"ispe")
        bits = decoded[first_coded(heif, aux)]["depth"][0]
        entry = {"item": aux, "kind": aux_kind(urn), "urn": urn, "width": struct.unpack_from(">I", size, 12)[0],
                 "height": struct.unpack_from(">I", size, 16)[0], "depth": bits,
                 "transforms": transforms_of(heif, aux), "depthRepresentation": None}
        if urn in (DEPTH_HEVC, DEPTH_MPEGB) and len(auxc) > 12 + len(urn) + 1:
            entry["depthRepresentation"] = depth_representation()
            theirs = depth_facts.get(aux)
            expected = {"z_near": entry["depthRepresentation"]["zNear"], "z_far": entry["depthRepresentation"]["zFar"],
                        "d_min": entry["depthRepresentation"]["dMin"], "d_max": entry["depthRepresentation"]["dMax"],
                        "type": 0, "disparity_reference_view": 0}
            if theirs != expected:
                raise CorpusError(f"{case['id']}: libheif reads the depth SEI as {theirs}, written {expected}")
        if aux not in by_id:
            differences.append(f"libheif does not list auxiliary item {aux}")
        auxiliary.append(entry)
    row["auxiliary"] = auxiliary
    if differences:
        row["difference"] = "; ".join(differences)
    return row


def transforms_of(heif, item):
    """The item's own clap (its eight values), irot (angle / 90) and imir (axis), each null when absent: D8 reports
    them through the layer's rule (ruling 7) and does not apply them."""
    clap, irot, imir = (heif.prop(item, kind) for kind in ("clap", "irot", "imir"))
    return {"clap": list(struct.unpack_from(">IIIIiIiI", clap, 8)) if clap else None,
            "irot": irot[8] & 3 if irot else None, "imir": imir[8] & 1 if imir else None}


def first_coded(heif, item):
    while heif.items[item]["type"] in ("grid", "iden"):
        item = heif.targets("dimg", item)[0]
    return item


def colr_of(heif, item):
    prop = heif.prop(item, "colr")
    if prop is None or prop[8:12] != b"nclx":
        return None
    primaries, transfer, matrix, flags = struct.unpack_from(">HHHB", prop, 12)
    return primaries, transfer, matrix, bool(flags & 0x80)


# -- Serving probe inputs (D16) -------------------------------------------------------------------------------------

PROBE_SIZE = (4032, 3024)
PROBE_TILE = 512
PROBE_STREAM = stream("probe-tile", kodak("kodim23", 128, 0), (PROBE_TILE, PROBE_TILE), qp=37)


def probe_layout(quarter):
    """(width, height, rows, columns) of the probe grid at quarter/4 of PROBE_SIZE: the fit sizes the serving measure
    writes (quarters 1-3) and the probe theory reads (quarter 4)."""
    width, height = PROBE_SIZE[0] * quarter // 4, PROBE_SIZE[1] * quarter // 4
    return width, height, -(-height // PROBE_TILE), -(-width // PROBE_TILE)


def probe_file(coded, quarter):
    """A grid of the one coded tile, repeated rows x columns times, cropped to the quarter's size."""
    width, height, rows, columns = probe_layout(quarter)
    f = File()
    tiles = [f.add_coded(coded, hidden=True) for _ in range(rows * columns)]
    grid = f.add_grid(tiles, rows, columns, width, height)
    return f.write(grid)


def build_probe(tools, work):
    """{name: bytes} of the probe inputs and probe.json describing them."""
    coded = Coded(PROBE_STREAM["id"], tools.encode_stream(PROBE_STREAM, work))
    files = {}
    rows = []
    for quarter in (1, 2, 3, 4):
        width, height, grid_rows, columns = probe_layout(quarter)
        name = f"heic-{width}x{height}.heic"
        files[name] = probe_file(coded, quarter)
        rows.append({"file": name, "width": width, "height": height, "rows": grid_rows, "columns": columns,
                     "tile": PROBE_TILE, "sha256": hg.sha256(files[name]), "bytes": len(files[name])})
    probe = {"generator": "tools/conformance/heic_generate.py --probe-out",
             "source": "kodim23.png at 128,0, one 512x512 HM-18.0 intra stream at QP 37 repeated in every tile",
             "licence": LICENCES["Kodak-unrestricted"], "files": rows}
    files["probe.json"] = (render_json(probe) + "\n").encode()
    return files


# -- Writing --------------------------------------------------------------------------------------------------------

def build(tools, work):
    coded = {}
    for name, spec in STREAMS.items():
        data = tools.encode_stream(spec, work)
        hashes, _, _ = tools.hevc.hashes(data, work)
        if len(hashes) != 1:
            raise CorpusError(f"stream {name}: {len(hashes)} pictures")
        coded[name] = Coded(name, data)
    p_slice = p_slice_stream(tools, work)
    rows, files = [], {}
    for case in cases(coded, p_slice):
        data = case["file"].write(case["primary"])
        files[f"cases/{case['id']}.heic"] = data
        rows.append(build_row(tools, case, data, files, work))
    for case_id, classes, data, ruling, origin, licence in libheif_files(tools, work):
        heif = Heif.read(data)
        case = decode_case(case_id, classes, None, heif.primary, ruling, origin=origin, licence=licence)
        files[f"cases/{case_id}.heic"] = data
        rows.append(build_row(tools, case, data, files, work))
    return rows, files


def write_corpus(out, rows, files, pins):
    os.makedirs(out)
    for rel, data in sorted(files.items()):
        path = os.path.join(out, rel)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as f:
            f.write(data)
    hm = pins["hm"]
    source = {
        "set": "commit", "generator": "tools/conformance/heic_generate.py", "build": "tools/conformance/hevc_build.py",
        "references": {"hm": hm["version"], "patches": "conformance/hevc/source.json",
                       "libheif": pins["libheif"]["version"], "libde265": hg.de265_version(pins),
                       "programs": "dec265 (MIT sample program), heic_reference and heif-enc over libheif (LGPL 3, "
                                   "run only) and x265 (GPL 2, run only inside libheif's encoder)"},
        "sources": [os.path.relpath(p, REPO).replace(os.sep, "/") for p in inputs_abs()],
        "licences": LICENCES, "bytes": sum(len(d) for d in files.values()),
        "differences": [{"id": r["id"], "difference": r["difference"], "ruling": r["ruling"]}
                        for r in rows if r.get("difference")],
    }
    for name, value in (("source.json", source), ("cases.json", {"schemaVersion": 1, "cases": rows})):
        with open(os.path.join(out, name), "w", encoding="utf-8", newline="\n") as f:
            f.write(render_json(value) + "\n")
    print(f"heic: {len(rows)} cases, {source['bytes']} bytes written; {len(source['differences'])} differences")


def inputs_abs():
    names = sorted({name for spec in STREAMS.values() for name in hg.source_names(spec["source"])}
                   | set(hg.source_names(P_SLICE_SOURCE[0])))
    return [os.path.join(hg.KODAK, f"{name}.png") for name in names] + [ICC]


def inputs():
    return [os.path.relpath(path, REPO).replace(os.sep, "/") for path in inputs_abs()]


def main(argv):
    parser = argparse.ArgumentParser(prog="heic_generate.py", description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--out")
    mode.add_argument("--inputs", action="store_true")
    mode.add_argument("--probe-out")
    args = parser.parse_args(argv)
    if args.inputs:
        print("\n".join(inputs()))
        return 0
    out = os.path.abspath(args.out or args.probe_out)
    if os.path.lexists(out):
        raise CorpusError(f"out-dir exists: {out}")
    tools = Tools()
    if args.probe_out:
        with tempfile.TemporaryDirectory(prefix="heic-probe-") as work:
            files = build_probe(tools, work)
            staging = os.path.join(work, "out")
            os.makedirs(staging)
            for name, data in sorted(files.items()):
                with open(os.path.join(staging, name), "wb") as f:
                    f.write(data)
            shutil.copytree(staging, out)
        print(f"heic probe: {len(files) - 1} files, {sum(len(d) for d in files.values())} bytes written")
        return 0
    with tempfile.TemporaryDirectory(prefix="heic-generate-") as work:
        rows, files = build(tools, work)
        staging = os.path.join(work, "out")
        write_corpus(staging, rows, files, tools.hevc.pins)
        shutil.copytree(staging, out)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv[1:]))
    except (CorpusError, OSError, ValueError, KeyError, subprocess.TimeoutExpired) as error:
        print(f"::error::heic_generate: {error}", file=sys.stderr)
        sys.exit(1)
