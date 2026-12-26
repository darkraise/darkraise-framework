"""The AVIF decode corpora (generate.py avif-decode, av1-streams, avif-decode-full and av1-streams-full dispatch here).

avif_decode_generate.py --corpus NAME --out DIR
avif_decode_generate.py --materialize NAME DIR [--root ROOT]
avif_decode_generate.py --inputs NAME

avif-decode (gate commit): libavif 1.4.2's tests/data AVIF files and the AOMedia av1-avif testFiles at the commit
avif_tools.json pins whose licence allows redistribution and commercial use and whose size fits the commit budget,
and the generated cases of GENERATED: each tool forced at 8, 10 and 12 bits, each layout, alpha, grids, iden,
transforms, brands, sequences, malformed and unsupported files, encoded by avif_decode_encode (libavif over the
libaom-screen build) and rewritten by this file's HEIF writer where a case needs a container libavif does not write.
av1-streams (gate commit): streams av1_headers.py composes from all-intra sequences, all-intra sequences at every
depth and layout, and as rows of their own the AV1 payloads of every avif-decode item and sample (cases/items/).
avif-decode-full and av1-streams-full (gate nightly, storage generated): the files a licence keeps out of the commit
set or that are too large for it, and every libaom 3.14.1 test vector up to its first inter frame; only source.json
and cases.json are committed, and --materialize fetches each case by the pin its row carries.

Every AV1 payload is decoded by dav1d and libaom's decoder (avif_reference planes) with film grain applied and not;
the two must agree or the generator stops. Container facts and assembled grid planes come from libavif
(avif_reference facts, strict and lenient), tool use counts from libaom-inspect's inspect and av1_headers.py's frame
headers. The expected outcome of each case is this decoder's ruling (the plan's D3, D9 and C1-C14): where libavif or
the decoders decide otherwise, the row's "difference" says how and source.json lists it.

--inputs NAME prints the files of other corpora the generator reads (av1-streams reads avif-decode's cases).
"""

import argparse
import hashlib
import json
import math
import os
import random
import shutil
import struct
import subprocess
import sys
import tarfile
import tempfile
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, HERE)

import av1_headers  # noqa: E402
import avif_build  # noqa: E402
import avif_generate  # noqa: E402
import generate  # noqa: E402

CORPORA = ("avif-decode", "av1-streams", "avif-decode-full", "av1-streams-full")
DEFAULT_ROOT = os.path.join(ROOT, "tests", "assets", "verification", "conformance")
TOOL_TIMEOUT_SECONDS = 1200
COMMIT_BYTE_CAP = 25 * 1024 * 1024
COMMIT_FILE_CAP = 1024 * 1024
# Licences under which a file may be committed: redistribution and commercial use allowed. THIRD-PARTY-NOTICES.md's
# "AVIF conformance corpus" section names each (AvifCorpusLicenceTests).
ALLOWED_LICENCES = {
    "BSD-2-Clause": "libavif's own licence (tests/data files marked \"same as libavif\")",
    "Kodak-unrestricted": "released by the Eastman Kodak Company for unrestricted usage",
    "CC-BY-3.0": "Creative Commons Attribution 3.0",
    "CC-BY-SA-3.0": "Creative Commons Attribution-ShareAlike 3.0",
    "CC-BY-SA-4.0": "Creative Commons Attribution-ShareAlike 4.0",
    "Signature-Edits": "Signature Edits' free raw photo licence: copy, modify and distribute, commercial use included",
    "generated": "written by this generator from the repository's own sources (the repository's licence)",
}
TOOL_NAMES = {0: "blocks", 1: "palette-luma", 2: "palette-chroma", 3: "intrabc", 4: "cfl", 5: "filter-intra",
              6: "skip", 7: "delta-q", 8: "delta-lf", 9: "segment", 26: "restoration-none",
              27: "restoration-wiener", 28: "restoration-sgrproj", 32: "tx-all-zero"}
TX_TYPES = ("DCT_DCT", "ADST_DCT", "DCT_ADST", "ADST_ADST", "FLIPADST_DCT", "DCT_FLIPADST", "FLIPADST_FLIPADST",
            "ADST_FLIPADST", "FLIPADST_ADST", "IDTX", "V_DCT", "H_DCT", "V_ADST", "H_ADST", "V_FLIPADST", "H_FLIPADST")
ALPHA_URNS = ("urn:mpeg:mpegB:cicp:systems:auxiliary:alpha", "urn:mpeg:hevc:2015:auxid:1")
MALFORMED, UNSUPPORTED, LIMIT = "MalformedFileException", "UnsupportedFormatException", "ImageLimitExceededException"
FRAME_HEADER_CAP = 8
# Property types the decoder understands (C13): an essential property outside this set is UnsupportedFormatException.
UNDERSTOOD = {"av1C", "ispe", "pixi", "colr", "clap", "irot", "imir", "auxC", "a1op", "lsel", "pasp", "clli", "mdcv",
              "cclv", "amve", "a1lx"}


class CorpusError(generate.GenerateError):
    pass


class DecoderDisagreement(CorpusError):
    """dav1d and libaom decode a payload differently, so it has no reference."""


def run(command, timeout=TOOL_TIMEOUT_SECONDS, env=None, check=True):
    result = subprocess.run(command, capture_output=True, text=True, timeout=timeout, env=env)
    if check and result.returncode != 0:
        raise CorpusError(f"{os.path.basename(command[0])} {' '.join(command[1:3])} failed ({result.returncode}): "
                          f"{result.stderr.strip()[:400]}")
    return result


def sha256_bytes(data):
    return hashlib.sha256(data).hexdigest()


def sha256_file(path):
    return generate.file_sha256(path)


def write_json(path, value):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(value, f, indent=1, sort_keys=False)
        f.write("\n")


# -- Pins and fetching --------------------------------------------------------------------------------------------

def corpus_pins(pins):
    return pins["corpora"]


def cache_dir():
    return os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")


def fetch_checked(url, check):
    """Downloads url once into the conformance cache, named by its SHA-256, after check(bytes) accepts it; returns
    (path, sha256). A later generate.fetch({url, sha256}) finds the same file."""
    os.makedirs(cache_dir(), exist_ok=True)
    index = os.path.join(cache_dir(), "avif-decode-urls.json")
    known = {}
    if os.path.isfile(index):
        with open(index, encoding="utf-8") as f:
            known = json.load(f)
    extension = os.path.splitext(urllib.request.urlparse(url).path)[1].lstrip(".") or "bin"
    digest = known.get(url)
    if digest:
        path = os.path.join(cache_dir(), f"{digest}.{extension}")
        if os.path.isfile(path) and sha256_file(path) == digest:
            return path, digest
    partial = os.path.join(cache_dir(), f".fetch-{os.getpid()}.partial")
    generate.download(url, partial, max_time=600)
    with open(partial, "rb") as f:
        data = f.read()
    problem = check(data)
    if problem:
        os.remove(partial)
        raise CorpusError(f"{url}: {problem}")
    digest = sha256_bytes(data)
    path = os.path.join(cache_dir(), f"{digest}.{extension}")
    os.replace(partial, path)
    known[url] = digest
    with open(index, "w", encoding="utf-8") as f:
        json.dump(known, f, indent=1, sort_keys=True)
    return path, digest


def git_blob_check(blob_sha1):
    def check(data):
        got = hashlib.sha1(b"blob %d\0" % len(data) + data).hexdigest()
        return None if got == blob_sha1 else f"git blob sha1 {got}, the tree says {blob_sha1}"
    return check


def sha1_check(sha1):
    def check(data):
        got = hashlib.sha1(data).hexdigest()
        return None if got == sha1 else f"sha1 {got}, test-data.sha1 says {sha1}"
    return check


def av1_avif_tree(pin):
    """{path: (blob sha1, size)} of the pinned av1-avif commit's testFiles, read once through GitHub's API and kept in
    the cache by commit."""
    path = os.path.join(cache_dir(), f"av1-avif-tree-{pin['commit']}.json")
    if not os.path.isfile(path):
        os.makedirs(cache_dir(), exist_ok=True)
        partial = path + ".partial"
        generate.download(pin["tree"].format(commit=pin["commit"]), partial, max_time=120)
        os.replace(partial, path)
    with open(path, encoding="utf-8") as f:
        tree = json.load(f)
    if tree.get("truncated"):
        raise CorpusError("the av1-avif tree listing is truncated")
    return {e["path"]: (e["sha"], e["size"]) for e in tree["tree"] if e["type"] == "blob"}


def libaom_vector_sha1s(pins):
    """{name: sha1} from libaom's test/test-data.sha1 in the pinned release."""
    with open(os.path.join(avif_build.source_dir("libaom", pins), "test", "test-data.sha1"), encoding="utf-8") as f:
        pairs = (line.split() for line in f if line.strip())
        return {name.lstrip("*"): sha1 for sha1, name in pairs}


def libaom_vector_names(pins):
    """The test vectors libaom 3.14.1's test/test_vectors.cc lists, in its order."""
    with open(os.path.join(avif_build.source_dir("libaom", pins), "test", "test_vectors.cc"), encoding="utf-8") as f:
        text = f.read()
    names = []
    for token in text.split('"'):
        if token.startswith("av1-1-b") and token not in names:
            names.append(token)
    return names


def libavif_data_dir(pins):
    return os.path.join(avif_build.source_dir("libavif", pins), "tests", "data")


# -- Tools --------------------------------------------------------------------------------------------------------

class Tools:
    def __init__(self, pins):
        if avif_build.check(pins):
            avif_build.build(pins)
        self.reference = avif_build.reference_path(pins)
        self.encode = avif_build.tool_path("avif_decode_encode", pins)
        self.inspect = avif_build.inspect_path(pins)

    def planes(self, path, decoder, grain):
        command = [self.reference, "planes", path, "--decoder", decoder] + ([] if grain else ["--no-grain"])
        result = run(command, check=False)
        if result.returncode not in (0, 3):
            raise CorpusError(f"avif_reference planes {path} --decoder {decoder}: {result.stderr.strip()[:300]}")
        return json.loads(result.stdout)

    def facts(self, path, lenient=False):
        result = run([self.reference, "facts", path] + (["--lenient"] if lenient else []), check=False)
        if result.returncode not in (0, 3):
            raise CorpusError(f"avif_reference facts {path}: {result.stderr.strip()[:300]}")
        return json.loads(result.stdout)

    def tool_counts(self, ivf):
        """Summed per-frame tool counts of inspect over an IVF file, or None when inspect cannot decode it."""
        result = run([self.inspect, ivf], check=False)
        if result.returncode != 0:
            return None
        try:
            frames = [f for f in json.loads(result.stdout) if f]
        except json.JSONDecodeError:
            return None
        totals = [0] * 40
        for frame in frames:
            for i, value in enumerate(frame.get("tools", [])):
                totals[i] += value
        return totals, frames

    def encode_file(self, out, sources, options):
        run([self.encode, "--out", out] + options + sources)


# -- Payload analysis ---------------------------------------------------------------------------------------------

def plane_record(frame):
    record = {k: frame[k] for k in ("width", "height", "depth", "layout")}
    return record, {"y": frame["y"], "u": frame["u"], "v": frame["v"]}


def decode_planes(tools, path):
    """Frames of path decoded by dav1d with grain and without, each cross-checked against libaom: (frames, error)."""
    out = {}
    for grain in (True, False):
        dav1d, aom = tools.planes(path, "dav1d", grain), tools.planes(path, "aom", grain)
        strip = lambda f: {k: v for k, v in f.items() if k != "frame_aom_md5"}  # noqa: E731
        if [strip(f) for f in dav1d["frames"]] != [strip(f) for f in aom["frames"]]:
            raise DecoderDisagreement(f"{os.path.basename(path)}: dav1d and libaom decode differently (grain "
                                      f"{grain}; dav1d {len(dav1d['frames'])} frames, {dav1d.get('error')}; libaom "
                                      f"{len(aom['frames'])} frames, {aom.get('error')})")
        if ("error" in dav1d) != ("error" in aom):
            raise DecoderDisagreement(f"{os.path.basename(path)}: one decoder refuses it (dav1d {dav1d.get('error')}, "
                              f"libaom {aom.get('error')})")
        out[grain] = dav1d
    frames = []
    for on, off in zip(out[True]["frames"], out[False]["frames"]):
        record, grain_planes = plane_record(on)
        _, plain = plane_record(off)
        record["grain"] = grain_planes
        record["noGrain"] = plain
        record["frame"] = on["frame"]
        if "frame_aom_md5" in on:
            record["frameAomMd5"] = on["frame_aom_md5"]
        frames.append(record)
    error = out[True].get("error") or out[False].get("error")
    return frames, error


def header_uses(record):
    """Frame-level features of av1_headers.py's record, as counts of frames."""
    sequence, uses = record["sequence"], {}

    def add(name, n=1):
        uses[name] = uses.get(name, 0) + n

    depth = sequence.get("BitDepth", 8)
    layout = "400" if sequence.get("mono_chrome") else {(1, 1): "420", (1, 0): "422", (0, 0): "444"}[
        (sequence["subsampling_x"], sequence["subsampling_y"])]
    for frame in record["frames"]:
        if frame.get("inter"):
            add("inter-frame")
            continue
        if frame.get("show_existing_frame"):
            add("show-existing")
            continue
        add(f"depth-{depth}")
        add(f"layout-{layout}")
        add(f"profile-{sequence['seq_profile']}")
        add("intra-only" if frame.get("frame_type") == av1_headers.INTRA_ONLY_FRAME else "key-frame")
        if not frame.get("show_frame", 1):
            add("hidden")
        if sequence.get("use_128x128_superblock"):
            add("sb128")
        else:
            add("sb64")
        if frame.get("use_superres"):
            add("superres")
        if (frame.get("film_grain_params") or {}).get("apply_grain"):
            add("film-grain")
        if frame.get("using_qmatrix"):
            add("quantizer-matrix")
        if frame.get("CodedLossless"):
            add("lossless")
        if frame.get("TileCols", 1) * frame.get("TileRows", 1) > 1:
            add("tiles")
        if frame.get("tile_groups", 1) > 1:
            add("tile-groups")
        if frame.get("segmentation_enabled"):
            add("segmentation")
            enabled = frame.get("FeatureEnabled") or []
            for segment in enabled:
                if segment and segment[0]:
                    add("segment-feature-alt-q")
                    break
            for segment in enabled:
                if segment and any(segment[1:5]):
                    add("segment-feature-alt-lf")
                    break
        if frame.get("delta_q_present"):
            add("delta-q-present")
        if frame.get("delta_lf_present"):
            add("delta-lf-present")
        if frame.get("loop_filter_delta_enabled") and (
                list(frame.get("loop_filter_ref_deltas") or []) != list(av1_headers.DEFAULT_REF_DELTAS)
                or any(frame.get("loop_filter_mode_deltas") or [])):
            add("loop-filter-deltas")
        if sequence.get("enable_cdef") and not frame.get("CodedLossless") and not frame.get("allow_intrabc") \
                and frame.get("cdef_bits") is not None:
            add("cdef")
        if frame.get("allow_screen_content_tools"):
            add("screen-content")
    return uses


def block_uses(totals):
    uses = {}
    for index, name in TOOL_NAMES.items():
        if totals[index]:
            uses[name] = totals[index]
    for t, name in enumerate(TX_TYPES):
        if totals[10 + t]:
            uses[f"tx-{name}"] = totals[10 + t]
    return uses


def analyse_stream(tools, path, work):
    """{frames, error, uses, record} of one AV1 stream (IVF, or one temporal unit of OBUs). A stream the decoder
    refuses for its structure (spatial layers, inter frames, the frame-header cap) may decode differently in dav1d and
    libaom: its planes are then left out and "reference" says why."""
    uses = {}
    try:
        record = av1_headers.read_record(path)
        uses.update(header_uses(record))
    except (av1_headers.HeaderError, KeyError, IndexError, struct.error, ValueError):
        record = None
    note = None
    try:
        frames, error = decode_planes(tools, path)
    except CorpusError as failure:
        structural = rule_stream({"record": record, "error": None}) if record else None
        if not structural or structural[0] == MALFORMED:
            raise
        frames, error, note = [], None, f"{failure}; no plane reference ({structural[1]})"
    ivf = path
    if not open(path, "rb").read(4) == b"DKIF":
        ivf = os.path.join(work, os.path.basename(path) + ".ivf")
        av1_headers.write_ivf(ivf, av1_headers.read_units(path), 0, 0)
    counted = None if error else tools.tool_counts(ivf)
    if counted:
        uses.update(block_uses(counted[0]))
    out = {"frames": frames, "error": error, "uses": dict(sorted(uses.items())), "record": record}
    if note:
        out["reference"] = note
    return out


# -- HEIF reading and writing -------------------------------------------------------------------------------------

def box(kind, payload):
    return struct.pack(">I4s", 8 + len(payload), kind.encode("latin-1")) + payload


def full_box(kind, version, flags, payload):
    return box(kind, struct.pack(">I", (version << 24) | flags) + payload)


class Heif:
    """A still HEIF file's items, properties and references, read from bytes and written back (no tracks)."""

    def __init__(self):
        self.major, self.minor, self.compatible = "avif", 0, ["avif", "mif1", "miaf"]
        self.items = {}       # id -> {"type", "name", "hidden", "payload", "props": [(box bytes, essential)]}
        self.refs = []        # (type, from, [to])
        self.primary = None
        self.moov = None

    @staticmethod
    def read(data):
        h = Heif()
        B, child, uint = av1_headers.boxes, av1_headers.child, av1_headers.uint
        ftyp = child(data, 0, len(data), "ftyp")
        h.major = data[ftyp[0]:ftyp[0] + 4].decode("latin-1")
        h.minor = uint(data, ftyp[0] + 4, 4)
        h.compatible = [data[a:a + 4].decode("latin-1") for a in range(ftyp[0] + 8, ftyp[1], 4)]
        moov = child(data, 0, len(data), "moov")
        if moov:
            h.moov = data[moov[0] - 8:moov[1]]
        meta = child(data, 0, len(data), "meta")
        if not meta:
            return h
        start, end = meta[0] + 4, meta[1]
        pitm = child(data, start, end, "pitm")
        if pitm:
            h.primary = uint(data, pitm[0] + 4, 2 if data[pitm[0]] == 0 else 4)
        iinf = child(data, start, end, "iinf")
        version = data[iinf[0]]
        for kind, s, e in B(data, iinf[0] + 4 + (2 if version == 0 else 4), iinf[1]):
            if kind != "infe":
                continue
            v, flags = data[s], uint(data, s + 1, 3)
            id_size = 2 if v == 2 else 4
            item = uint(data, s + 4, id_size)
            at = s + 4 + id_size + 2
            item_type = data[at:at + 4].decode("latin-1")
            name_end = data.index(b"\0", at + 4, e) if b"\0" in data[at + 4:e] else e
            h.items[item] = {"type": item_type, "name": data[at + 4:name_end].decode("utf-8", "replace"),
                             "hidden": bool(flags & 1), "payload": b"", "props": []}
        idat = child(data, start, end, "idat")
        iloc = child(data, start, end, "iloc")
        at = iloc[0]
        version = data[at]
        at += 4
        offset_size, length_size = data[at] >> 4, data[at] & 15
        base_size, index_size = data[at + 1] >> 4, (data[at + 1] & 15) if version in (1, 2) else 0
        at += 2
        count = uint(data, at, 2 if version < 2 else 4)
        at += 2 if version < 2 else 4
        for _ in range(count):
            item = uint(data, at, 2 if version < 2 else 4)
            at += 2 if version < 2 else 4
            method = 0
            if version in (1, 2):
                method = uint(data, at, 2) & 15
                at += 2
            at += 2
            base = uint(data, at, base_size)
            at += base_size
            extents = uint(data, at, 2)
            at += 2
            payload = bytearray()
            for _ in range(extents):
                at += index_size
                offset = uint(data, at, offset_size)
                at += offset_size
                length = uint(data, at, length_size)
                at += length_size
                origin, limit = (idat[0], idat[1]) if method == 1 and idat else (0, len(data))
                start_at = origin + base + offset
                if start_at + length > limit:
                    raise ValueError(f"item {item}'s extent runs past the end of its data")
                payload += data[start_at:start_at + length]
            if item in h.items:
                h.items[item]["payload"] = bytes(payload)
        iref = child(data, start, end, "iref")
        if iref:
            wide = data[iref[0]] != 0
            for kind, s, e in B(data, iref[0] + 4, iref[1]):
                size = 4 if wide else 2
                source = uint(data, s, size)
                n = uint(data, s + size, 2)
                h.refs.append((kind, source, [uint(data, s + size + 2 + i * size, size) for i in range(n)]))
        iprp = child(data, start, end, "iprp")
        ipco = child(data, *iprp, "ipco")
        properties = [data[s - 8:e] for _, s, e in B(data, *ipco)]
        for kind, s, e in B(data, *iprp):
            if kind != "ipma":
                continue
            v, flags = data[s], uint(data, s + 1, 3)
            at = s + 4
            entries = uint(data, at, 4)
            at += 4
            for _ in range(entries):
                item = uint(data, at, 2 if v < 1 else 4)
                at += 2 if v < 1 else 4
                n = data[at]
                at += 1
                for _ in range(n):
                    if flags & 1:
                        value, at = uint(data, at, 2), at + 2
                        essential, index = value >> 15, value & 0x7FFF
                    else:
                        value, at = data[at], at + 1
                        essential, index = value >> 7, value & 0x7F
                    if item in h.items and index:
                        h.items[item]["props"].append((properties[index - 1], bool(essential)))
        return h

    def write(self):
        if self.moov is not None:
            raise CorpusError("the HEIF writer writes stills only")
        ftyp = box("ftyp", self.major.encode() + struct.pack(">I", self.minor)
                   + b"".join(c.encode() for c in self.compatible))
        ids = sorted(self.items)

        def meta(offsets):
            hdlr = full_box("hdlr", 0, 0, b"\0\0\0\0pict" + b"\0" * 12 + b"\0")
            pitm = full_box("pitm", 0, 0, struct.pack(">H", self.primary))
            iloc = struct.pack(">BBH", 0x44, 0x00, len(ids))
            for item in ids:
                iloc += struct.pack(">HHHII", item, 0, 1, offsets.get(item, 0), len(self.items[item]["payload"]))
            iloc = full_box("iloc", 0, 0, iloc)
            infes = b"".join(
                full_box("infe", 2, 1 if self.items[i]["hidden"] else 0,
                         struct.pack(">HH", i, 0) + self.items[i]["type"].encode() + self.items[i]["name"].encode()
                         + b"\0") for i in ids)
            iinf = full_box("iinf", 0, 0, struct.pack(">H", len(ids)) + infes)
            iref = b""
            if self.refs:
                iref = full_box("iref", 0, 0, b"".join(
                    box(kind, struct.pack(">HH", source, len(targets)) + b"".join(struct.pack(">H", t)
                                                                                  for t in targets))
                    for kind, source, targets in self.refs))
            pool, entries = [], []
            for item in ids:
                associations = []
                for prop, essential in self.items[item]["props"]:
                    if prop not in pool:
                        pool.append(prop)
                    associations.append((pool.index(prop) + 1) | (0x80 if essential else 0))
                entries.append(struct.pack(">HB", item, len(associations)) + bytes(associations))
            ipco = box("ipco", b"".join(pool))
            ipma = full_box("ipma", 0, 0, struct.pack(">I", len(entries)) + b"".join(entries))
            return full_box("meta", 0, 0, hdlr + pitm + iloc + iinf + iref + box("iprp", ipco + ipma))

        size = len(ftyp) + len(meta({})) + 8
        offsets, at = {}, size
        for item in ids:
            offsets[item] = at
            at += len(self.items[item]["payload"])
        return ftyp + meta(offsets) + box("mdat", b"".join(self.items[i]["payload"] for i in ids))

    def prop(self, item, kind):
        return next((p for p, _ in self.items[item]["props"] if p[4:8] == kind.encode()), None)

    def targets(self, kind, source):
        return [t for k, s, ts in self.refs for t in ts if k == kind and s == source]

    def sources(self, kind, target):
        return [s for k, s, ts in self.refs if k == kind and target in ts]

    def next_id(self):
        return max(self.items) + 1


def prop_box(kind, payload, version_flags=None):
    if version_flags is None:
        return box(kind, payload)
    return full_box(kind, version_flags[0], version_flags[1], payload)


def irot_box(angle):
    return box("irot", bytes([angle & 3]))


def imir_box(axis):
    return box("imir", bytes([axis & 1]))


def clap_box(values):
    return box("clap", struct.pack(">IIIIiIiI", *values))


def ispe_box(width, height):
    return full_box("ispe", 0, 0, struct.pack(">II", width, height))


def grid_payload(rows, columns, width, height):
    wide = width > 0xFFFF or height > 0xFFFF
    return bytes([0, 1 if wide else 0, rows - 1, columns - 1]) + (
        struct.pack(">II", width, height) if wide else struct.pack(">HH", width, height))


def parse_grid(payload):
    if len(payload) < 8:
        return None
    wide = payload[1] & 1
    if wide and len(payload) < 12:
        return None
    width, height = struct.unpack_from(">II" if wide else ">HH", payload, 4)
    return {"rows": payload[2] + 1, "columns": payload[3] + 1, "outputWidth": width, "outputHeight": height}


def auxc_urn(prop):
    data = prop[12:]
    return data[:data.index(b"\0")].decode("utf-8", "replace") if b"\0" in data else data.decode("utf-8", "replace")


def ispe_of(heif, item):
    prop = heif.prop(item, "ispe")
    return struct.unpack_from(">II", prop, 12) if prop else None


def av1c_format(prop):
    """(depth, layout) of an av1C property box."""
    b = prop[8:]
    depth = 12 if b[2] & 0x20 else (10 if b[2] & 0x40 else 8)
    layout = "400" if b[2] & 0x10 else {(1, 1): "420", (1, 0): "422", (0, 0): "444"}[((b[2] >> 3) & 1, (b[2] >> 2) & 1)]
    return depth, layout


TRANSFORMS = ("clap", "irot", "imir")


def transforms_of(heif, item):
    return [p[4:8].decode() for p, _ in heif.items[item]["props"] if p[4:8].decode() in TRANSFORMS]


def transform_props(heif, item):
    return [p for p, _ in heif.items[item]["props"] if p[4:8].decode() in TRANSFORMS]


# -- Rulings ------------------------------------------------------------------------------------------------------

INT32_MIN, INT32_MAX = -(1 << 31), (1 << 31) - 1


def clap_refusal(prop, width, height):
    """Why libavif 1.4.2's avifCropRectFromCleanApertureBox refuses a clap box for an image of this size, or None.
    Ported with its int32 fraction arithmetic, whose overflows are refusals too."""
    values = [v - (1 << 32) if v > INT32_MAX else v for v in struct.unpack_from(">8I", prop, 8)]
    width_n, width_d, height_n, height_d, horiz_n, horiz_d, vert_n, vert_d = values
    if min(width_d, height_d, horiz_d, vert_d) <= 0:
        return "a denominator that is not strictly positive"
    if width_n < 0 or height_n < 0:
        return "a negative width or height"
    if math.fmod(width_n, width_d) or math.fmod(height_n, height_d):
        return "a width or height that is not an integer"
    if width > INT32_MAX or height > INT32_MAX:
        return "an image dimension above INT32_MAX"

    def simplify(f):
        g = math.gcd(*f)
        return (int(f[0] / g), int(f[1] / g)) if g > 1 else f

    def combine(a, b, sign):
        a, b = simplify(a), simplify(b)
        if a[1] != b[1]:
            parts = (a[0] * b[1], a[1] * b[1], b[0] * a[1], b[1] * a[1])
            if any(not INT32_MIN <= v <= INT32_MAX for v in parts):
                return None
            a, b = (parts[0], parts[1]), (parts[2], parts[3])
        n = a[0] + sign * b[0]
        return None if not INT32_MIN <= n <= INT32_MAX else simplify((n, a[1]))

    def centre(dim):
        return (dim, 2) if dim % 2 else (dim >> 1, 1)

    clap_w, clap_h = int(width_n / width_d), int(height_n / height_d)
    crop = []
    for dim, off, half in ((width, (horiz_n, horiz_d), clap_w), (height, (vert_n, vert_d), clap_h)):
        centred = combine(centre(dim), off, 1)
        if centred is None:
            return "the cropped centre overflows"
        corner = combine(centred, (half, 2), -1)
        if corner is None:
            return "the crop offset overflows"
        if math.fmod(corner[0], corner[1]):
            return "a crop offset that is not an integer"
        crop.append(corner)
    if crop[0][0] < 0 or crop[1][0] < 0:
        return "a negative crop offset"
    x, y = crop[0][0] // crop[0][1], crop[1][0] // crop[1][1]
    if clap_w == 0 or clap_h == 0:
        return "a zero width or height"
    if x + clap_w > width or y + clap_h > height:
        return "a crop rectangle outside the image"
    return None


def track_info(data):
    """[(track id, handler, sample count, all sync)] of each track."""
    child, uint = av1_headers.child, av1_headers.uint
    out = []
    moov = child(data, 0, len(data), "moov")
    if not moov:
        return out
    for kind, s, e in av1_headers.boxes(data, *moov):
        if kind != "trak":
            continue
        tkhd = child(data, s, e, "tkhd")
        track = uint(data, tkhd[0] + (20 if data[tkhd[0]] == 1 else 12), 4)
        mdia = child(data, s, e, "mdia")
        hdlr = child(data, *mdia, "hdlr")
        handler = data[hdlr[0] + 8:hdlr[0] + 12].decode("latin-1")
        stbl = child(data, *child(data, *mdia, "minf"), "stbl")
        stsz = child(data, *stbl, "stsz")
        count = uint(data, stsz[0] + 8, 4)
        stss = child(data, *stbl, "stss")
        sync = stss is None or uint(data, stss[0] + 4, 4) == count
        out.append((track, handler, count, sync))
    return out


def rule(data, payloads):
    """The decoder's expected outcome for a whole AVIF file: ({"outcome", "exception"|"frames", "warnings"}, ruling
    text). payloads maps each AV1 payload name to its analysis."""
    def refuse(exception, why):
        return {"outcome": "exception", "exception": exception}, why

    try:
        heif = Heif.read(data)
    except (av1_headers.HeaderError, struct.error, ValueError, KeyError, TypeError, IndexError, AttributeError) as e:
        return refuse(MALFORMED, f"the container does not parse ({type(e).__name__})")
    tracks = [t for t in track_info_safe(data) if t[1] in ("pict", "vide")]
    has_items = heif.primary is not None
    # D9: avis decodes the track, avif the primary item, any other major brand the track when there is one.
    use_track = bool(tracks) and (heif.major != "avif" or not has_items)
    warnings = []
    if use_track:
        colour = tracks[0]
        for name, analysis in payloads.items():
            if name.startswith(f"track-{colour[0]}") and analysis["error"]:
                return refuse(MALFORMED, f"{name}: {analysis['error']}")
        if colour[3] or not has_items:
            if not colour[3]:
                warnings.append("avif.inter-sequence")
            verdict = rule_colour(track_nclx(data, colour[0]), payloads.get(f"track-{colour[0]}-0.obu"), warnings)
            if verdict:
                return refuse(*verdict)
            if colour[3]:
                return {"outcome": "decode", "frames": colour[2], "warnings": warnings}, \
                    "D9: the track, every sample a sync sample"
            return {"outcome": "decode", "frames": 1, "warnings": warnings}, \
                "decision 1: an inter-coded track without a primary item decodes its first sample as a still"
        warnings.append("avif.inter-sequence")
    if not has_items:
        return refuse(MALFORMED, "no primary item and no image track")
    if heif.primary not in heif.items:
        return refuse(MALFORMED, "pitm names no item")
    verdict = rule_item(heif, heif.primary, payloads, set())
    if verdict:
        return verdict
    for alpha in alpha_items(heif, heif.primary):
        verdict = rule_alpha(heif, heif.primary, alpha, payloads)
        if verdict:
            return verdict
    why = "decision 1: an inter-coded track decodes as its primary item" if warnings else "the primary item decodes"
    verdict = rule_colour(item_nclx(heif, heif.primary), payloads.get(f"item-{first_coded(heif, heif.primary)}.obu"),
                          warnings)
    if verdict:
        return refuse(*verdict)
    return {"outcome": "decode", "frames": 1, "warnings": warnings}, why


def nclx_of(box):
    """(primaries, transfer, matrix, full range) of a colr box of type nclx, else None."""
    if box[4:8] != b"colr" or box[8:12] != b"nclx" or len(box) < 19:
        return None
    primaries, transfer, matrix = struct.unpack_from(">HHH", box, 12)
    return primaries, transfer, matrix, bool(box[18] & 0x80)


def item_nclx(heif, item):
    return next((n for n in (nclx_of(p) for p, _ in heif.items[item]["props"]) if n), None)


def track_nclx(data, track):
    """The first nclx colr of a track's av01 sample entry, as AvifTrackReader reads it, else None."""
    child, boxes, uint = av1_headers.child, av1_headers.boxes, av1_headers.uint
    try:
        for kind, s, e in boxes(data, *child(data, 0, len(data), "moov")):
            if kind != "trak":
                continue
            tkhd = child(data, s, e, "tkhd")
            if uint(data, tkhd[0] + (20 if data[tkhd[0]] == 1 else 12), 4) != track:
                continue
            stbl = child(data, *child(data, *child(data, s, e, "mdia"), "minf"), "stbl")
            stsd = child(data, *stbl, "stsd")
            entry = next(((k, es, ee) for k, es, ee in boxes(data, stsd[0] + 8, stsd[1])), None)
            if entry is None or entry[0] != "av01":
                return None
            for kind, cs, ce in boxes(data, entry[1] + 78, entry[2]):
                if kind == "colr":
                    nclx = nclx_of(data[cs - 8:ce])
                    if nclx:
                        return nclx
            return None
    except (TypeError, IndexError, struct.error):
        return None
    return None


def first_coded(heif, item):
    """The coded item whose header stands for a derived item's: its first source, followed down."""
    seen = set()
    while item in heif.items and item not in seen and heif.items[item]["type"] != "av01":
        seen.add(item)
        sources = heif.targets("dimg", item)
        if not sources:
            return None
        item = sources[0]
    return item


# YuvToRgb's refusals, which are libavif's reformat's: constant-luminance and ICtCp matrices and the reserved values.
UNSUPPORTED_MATRICES = {3, 10, 11, 13, 14}


def rule_colour(nclx, analysis, warnings):
    """C7: the colour the conversion uses (the nclx box, else the sequence header's description, else BT.601 with
    heif.colour-unspecified, put first in warnings); (exception, why) when YuvToRgb refuses it, else None."""
    record = (analysis or {}).get("record")
    if record is None:
        return None
    sequence = record["sequence"]
    full_range = bool(sequence.get("color_range"))
    if nclx:
        matrix, full_range = nclx[2], nclx[3]
    elif sequence.get("color_description_present_flag"):
        matrix = sequence["matrix_coefficients"]
    else:
        matrix = 6
        warnings.insert(0, "heif.colour-unspecified")
    if matrix in UNSUPPORTED_MATRICES or matrix >= 18 or (matrix in (8, 16, 17) and not full_range):
        return UNSUPPORTED, f"C7: matrix coefficients {matrix} in {'full' if full_range else 'limited'} range"
    if matrix in (16, 17):
        return UNSUPPORTED, f"C7: matrix coefficients {matrix} (YCgCo-R) need RGB shallower than the coded samples"
    if matrix == 0 and not sequence.get("mono_chrome") and sequence.get("subsampling_x"):
        return UNSUPPORTED, "C7: the identity matrix with subsampled chroma"
    return None


def track_info_safe(data):
    try:
        return track_info(data)
    except (struct.error, TypeError, IndexError, UnicodeDecodeError):
        return []


def alpha_items(heif, item):
    out = []
    for source in heif.sources("auxl", item):
        prop = heif.prop(source, "auxC")
        if prop and auxc_urn(prop) in ALPHA_URNS:
            out.append(source)
    return out


def coded_format(heif, item):
    """(depth, layout) of a coded item, or of a derived item's first coded source."""
    seen = set()
    while item not in seen and item in heif.items:
        seen.add(item)
        if heif.items[item]["type"] == "av01":
            prop = heif.prop(item, "av1C")
            return av1c_format(prop) if prop else None
        sources = heif.targets("dimg", item)
        if not sources:
            return None
        item = sources[0]
    return None


def rule_item(heif, item, payloads, path):
    def refuse(exception, why):
        return {"outcome": "exception", "exception": exception}, why

    if item in path:
        return refuse(MALFORMED, "C8: a derivation cycle")
    if len(path) >= 8:
        return refuse(LIMIT, "C8: nesting deeper than MaxNestingDepth")
    entry = heif.items[item]
    for prop, essential in entry["props"]:
        if essential and prop[4:8].decode("latin-1") not in UNDERSTOOD:
            return refuse(UNSUPPORTED, f"C13: essential property {prop[4:8].decode('latin-1')!r} is not understood")
    order = transforms_of(heif, item)
    if order != [t for t in TRANSFORMS if t in order]:
        return refuse(UNSUPPORTED, f"C9: transforms associated as {order}, not in MIAF's order")
    clap = heif.prop(item, "clap")
    if clap:
        size = ispe_of(heif, item)
        if size is None and entry["type"] == "grid":
            grid = parse_grid(entry["payload"])
            size = (grid["outputWidth"], grid["outputHeight"]) if grid else None
        if size is None:
            return refuse(MALFORMED, "C9: a clap on an item of no known size")
        why = clap_refusal(clap, *size)
        if why:
            return refuse(MALFORMED, f"C9: avifCropRectFromCleanApertureBox refuses the clap ({why})")
    if entry["type"] == "av01":
        if not heif.prop(item, "av1C"):
            return refuse(MALFORMED, "an av01 item without av1C")
        if not heif.prop(item, "ispe") and not path:
            return refuse(MALFORMED, "an image item without ispe")
        analysis = payloads.get(f"item-{item}.obu")
        if analysis is None:
            return refuse(MALFORMED, "the item's data cannot be read")
        a1op = heif.prop(item, "a1op")
        verdict = rule_stream(analysis, a1op[8] if a1op and len(a1op) > 8 else 0)
        if verdict:
            return refuse(*verdict)
        return None
    if entry["type"] == "grid":
        grid = parse_grid(entry["payload"])
        tiles = heif.targets("dimg", item)
        if grid is None:
            return refuse(MALFORMED, "C8: the grid's data is shorter than ImageGrid")
        if len(tiles) != grid["rows"] * grid["columns"]:
            return refuse(MALFORMED, "C8: the grid names another number of tiles than rows x columns")
        if len(set(tiles)) != len(tiles):
            return refuse(MALFORMED, "C8: a grid naming one tile twice in dimg")
        for other in heif.items:
            if other != item and heif.items[other]["type"] == "grid" and set(heif.targets("dimg", other)) & set(tiles):
                return refuse(UNSUPPORTED, "C8: a tile shared by two grids")
        sizes, formats, configs = set(), set(), set()
        for tile in tiles:
            if tile not in heif.items:
                return refuse(MALFORMED, "C8: dimg names no item")
            if transforms_of(heif, tile):
                return refuse(UNSUPPORTED, "C9: transforms on a grid tile")
            if heif.items[tile]["type"] != "av01":
                return refuse(UNSUPPORTED, "C8: a grid tile that is not coded")
            verdict = rule_item(heif, tile, payloads, path | {item})
            if verdict:
                return verdict
            sizes.add(ispe_of(heif, tile))
            formats.add(coded_format(heif, tile))
            configs.add(heif.prop(tile, "av1C"))
        if len(sizes) != 1 or len(formats) != 1:
            return refuse(MALFORMED, "C8: grid tiles of different sizes or layouts")
        if len(configs) != 1:
            return refuse(MALFORMED, "D9: grid tiles with different av1C")
        tile_w, tile_h = next(iter(sizes)) or (0, 0)
        if not ((grid["columns"] - 1) * tile_w < grid["outputWidth"] <= grid["columns"] * tile_w
                and (grid["rows"] - 1) * tile_h < grid["outputHeight"] <= grid["rows"] * tile_h):
            return refuse(MALFORMED, "C8: tiles overhang the grid's output by a tile or more, or fall short of it")
        return None
    if entry["type"] == "iden":
        sources = heif.targets("dimg", item)
        if len(sources) != 1 or sources[0] not in heif.items:
            return refuse(MALFORMED, "C8: an iden item without exactly one source")
        if transforms_of(heif, sources[0]):
            return refuse(UNSUPPORTED, "C9: transforms on an iden source")
        return rule_item(heif, sources[0], payloads, path | {item})
    if entry["type"] == "iovl":
        return refuse(UNSUPPORTED, "C8: iovl")
    return refuse(UNSUPPORTED, f"D9: a primary item of type {entry['type']!r}")


def rule_stream(analysis, operating_point=0):
    """(exception, why) for an AV1 payload the decoder refuses at the operating point, else None. As libaom's
    read_sequence_header_obu, an operating point the sequence does not have selects 0; frames outside it are dropped."""
    record = analysis.get("record")
    if record:
        idcs = record["sequence"].get("operating_point_idc")
        idcs = idcs if isinstance(idcs, list) else [idcs]
        idc = idcs[operating_point if operating_point < len(idcs) else 0] or 0
        if idc and bin((idc >> 8) & 0xFF).count("1") > 1:
            return UNSUPPORTED, "D3: an operating point with more than one spatial layer"
        frames = [f for f in record["frames"]
                  if not idc or ((idc >> f.get("temporal_id", 0)) & 1 and (idc >> (f.get("spatial_id", 0) + 8)) & 1)]
        if any(f.get("inter") for f in frames):
            return UNSUPPORTED, "D3: an inter frame"
        per_unit = {}
        for frame in frames:
            per_unit[frame.get("unit", 0)] = per_unit.get(frame.get("unit", 0), 0) + 1
        if per_unit and max(per_unit.values()) > FRAME_HEADER_CAP:
            return LIMIT, f"D10: more than {FRAME_HEADER_CAP} frame headers in one temporal unit"
    if analysis["error"]:
        return MALFORMED, f"the AV1 decoders refuse it: {analysis['error']}"
    if record is None:
        return MALFORMED, "the AV1 headers do not parse"
    return None


def rule_alpha(heif, colour, alpha, payloads):
    def refuse(exception, why):
        return {"outcome": "exception", "exception": exception}, why

    verdict = rule_item(heif, alpha, payloads, set())
    if verdict:
        return verdict
    own, theirs = transform_props(heif, alpha), transform_props(heif, colour)
    if own and own != theirs:
        return refuse(UNSUPPORTED, "C10: alpha with transforms other than its colour item's")
    colour_size, alpha_size = ispe_of(heif, colour), ispe_of(heif, alpha)
    if alpha_size and colour_size and alpha_size != colour_size:
        return refuse(UNSUPPORTED, "C10: alpha of another size than its colour item")
    colour_format, alpha_format = coded_format(heif, colour), coded_format(heif, alpha)
    if colour_format and alpha_format and colour_format[0] != alpha_format[0]:
        return refuse(UNSUPPORTED, "C10: alpha of another bit depth than its colour item")
    return None


def difference(expected, facts):
    """How libavif's strict reading differs from the ruling, or None."""
    if "error" in facts and expected["outcome"] == "decode":
        return f"libavif refuses it ({facts['error']}, {facts.get('stage')}); the decoder decodes it"
    if "error" not in facts and expected["outcome"] == "exception":
        return f"libavif decodes it; the decoder refuses it with {expected['exception']}"
    if "error" not in facts and expected.get("frames") not in (None, facts.get("frames")):
        return f"libavif reads {facts.get('frames')} frames; the decoder delivers {expected['frames']}"
    return None


# -- Analysing a whole AVIF file ----------------------------------------------------------------------------------

def analyse_avif(tools, path, work):
    """The reference record of one AVIF file: facts, grid layout, each payload's planes and uses, the ruling."""
    try:
        return analyse_avif_file(tools, path, work)
    except CorpusError as e:
        raise type(e)(f"{os.path.basename(path)}: {e}") from e


def analyse_avif_file(tools, path, work):
    with open(path, "rb") as f:
        data = f.read()
    facts = tools.facts(path)
    row = {"facts": facts}
    if "error" in facts:
        row["lenient"] = tools.facts(path, lenient=True)
    payload_dir = os.path.join(work, "payloads-" + hashlib.sha256(data).hexdigest()[:16])
    os.makedirs(payload_dir, exist_ok=True)
    try:
        payloads = av1_headers.avif_payloads(data)
    except (av1_headers.HeaderError, struct.error, IndexError, TypeError, UnicodeDecodeError):
        payloads = []
    analyses, streams = {}, []
    by_track = {}
    for name, payload in payloads:
        if name.startswith("track-"):
            by_track.setdefault(name.rsplit("-", 1)[0], []).append(payload)
            continue
        item_path = os.path.join(payload_dir, name)
        with open(item_path, "wb") as f:
            f.write(payload)
        analyses[name] = analyse_stream(tools, item_path, payload_dir)
        streams.append((name, item_path))
    for track, samples in sorted(by_track.items()):
        ivf = os.path.join(payload_dir, f"{track}.ivf")
        av1_headers.write_ivf(ivf, samples, 0, 0)
        analysis = analyse_stream(tools, ivf, payload_dir)
        streams.append((f"{track}.ivf", ivf))
        analyses[f"{track}.ivf"] = analysis
        for i in range(len(samples)):
            analyses[f"{track}-{i}.obu"] = analysis
    expected, why = rule(data, analyses)
    row["expected"] = expected
    row["ruling"] = why
    diff = difference(expected, facts)
    if diff:
        row["difference"] = diff
    try:
        heif = Heif.read(data)
        grids = {}
        for item, entry in heif.items.items():
            if entry["type"] == "grid":
                grid = parse_grid(entry["payload"])
                if grid:
                    grid["tiles"] = heif.targets("dimg", item)
                    grids[str(item)] = grid
        if grids:
            row["grids"] = grids
        row["primary"] = heif.primary
        roles = {}
        for item in heif.items:
            if heif.items[item]["type"] == "av01":
                role = "primary" if item == heif.primary else "item"
                if any(item in heif.targets("dimg", g) for g in heif.items if heif.items[g]["type"] == "grid"):
                    role = "tile"
                prop = heif.prop(item, "auxC")
                if prop:
                    role = "alpha" if auxc_urn(prop) in ALPHA_URNS else "auxiliary"
                roles[f"item-{item}.obu"] = role
    except (av1_headers.HeaderError, struct.error, ValueError, KeyError, TypeError, IndexError, AttributeError):
        roles = {}
    row["payloads"] = [{"name": name, "role": roles.get(name, "sample" if name.startswith("track") else "item"),
                        "frames": analyses[name]["frames"], "uses": analyses[name]["uses"],
                        **({"error": analyses[name]["error"]} if analyses[name]["error"] else {})}
                       for name, _ in streams]
    return row, streams, analyses


def stream_expected(analysis):
    verdict = rule_stream(analysis)
    if verdict:
        return {"outcome": "exception", "exception": verdict[0]}, verdict[1]
    return {"outcome": "decode", "frames": len(analysis["frames"])}, "every frame decodes"


# -- Sources ------------------------------------------------------------------------------------------------------

def crop(width, height, pixels, x0, y0, w, h, channels=3):
    return [pixels[((y0 + y) * width + x0 + x) * channels + c] for y in range(h) for x in range(w) for c in range(channels)]


def write_sources(work):
    """Writes the generated cases' PNG sources into work/sources and returns {name: path}."""
    out = os.path.join(work, "sources")
    os.makedirs(out, exist_ok=True)
    width, height, pixels = avif_generate.photo()
    rng = random.Random(20261216)
    table = {}

    def put(name, w, h, channels, depth, samples):
        path = os.path.join(out, f"{name}.png")
        avif_generate.png(path, w, h, channels, depth, samples)
        table[name] = path

    photo = crop(width, height, pixels, 0, 0, 192, 148)
    put("photo", 192, 148, 3, 8, photo)
    put("photo16", 192, 148, 3, 16, [v * 257 ^ rng.randrange(256) for v in photo])
    put("wide-0", 192, 148, 3, 8, photo)
    put("wide-1", 192, 148, 3, 8, crop(width, height, pixels, 35, 1, 192, 148))

    def with_alpha(rgb, w, h, seed):
        r = random.Random(seed)
        out_samples = []
        for y in range(h):
            for x in range(w):
                d = abs(x - w // 2) + abs(y - h // 2)
                a = max(0, min(255, 300 - d * 512 // (w + h) + r.randint(-3, 3)))
                out_samples += rgb[(y * w + x) * 3:(y * w + x) * 3 + 3] + [a]
        return out_samples

    put("rgba", 192, 148, 4, 8, with_alpha(photo, 192, 148, 7))
    put("rgba16", 192, 148, 4, 16, [v * 257 for v in with_alpha(photo, 192, 148, 7)])
    for i, (x, y) in enumerate(((0, 0), (96, 0), (0, 64), (96, 64))):
        cell = crop(width, height, pixels, x, y, 96, 64)
        put(f"cell-{i}", 96, 64, 3, 8, cell)
        put(f"cell-rgba-{i}", 96, 64, 4, 8, with_alpha(cell, 96, 64, 11 + i))
    for i in range(4):
        frame = crop(width, height, pixels, 20 + 17 * i, 9 + 11 * i, 96, 64)
        put(f"frame-{i}", 96, 64, 3, 8, frame)
        put(f"frame-rgba-{i}", 96, 64, 4, 8, with_alpha(frame, 96, 64, 21 + i))
        put(f"frame16-{i}", 96, 64, 3, 16, [v * 257 ^ rng.randrange(256) for v in frame])
    # Large blocks under 128x128 superblocks that are not skipped, so one CDEF index covers several 64x64 units: the
    # photo doubled by repetition, and a smooth gradient with a little texture.
    put("photo-x2", 384, 296, 3, 8, [photo[((y // 2) * 192 + x // 2) * 3 + c]
                                     for y in range(296) for x in range(384) for c in range(3)])
    texture = random.Random(20261217)
    put("smooth", 256, 256, 3, 8, [min(255, max(0, (x + y) // 2 + (40 if c == 0 else 0) + texture.randint(-2, 2)))
                                   for y in range(256) for x in range(256) for c in range(3)])
    # Two-level glyph tiles: palette's content.
    tile = [[rng.choice((0, 255)) for _ in range(16)] for _ in range(16)]
    screen = []
    for y in range(128):
        for x in range(128):
            v = tile[y % 16][x % 16] if (x // 16 + y // 16) % 3 else 40
            screen += [v, v, 255 - v]
    put("screen", 128, 128, 3, 8, screen)
    # A 64x64 noise tile repeated with a varying offset: intra block copy's content (AV1 allows copies only from at
    # least 256 pixels back in a superblock row or from rows above, so the image is 512 pixels square).
    noise = [[[rng.randrange(256) for _ in range(3)] for _ in range(64)] for _ in range(64)]
    ibc = []
    for y in range(512):
        for x in range(512):
            k = (x // 64) * 3 + (y // 64) * 5
            bump = 12 if (x // 64 + y // 64) % 2 and x % 64 < 20 else 0
            ibc += [min(255, max(0, v + ((x * 7 + y * 3 + k * 11) % 9 - 4) * 3 + bump)) for v in noise[y % 64][x % 64]]
    put("ibc", 512, 512, 3, 8, ibc)
    return table


# -- Generated cases ----------------------------------------------------------------------------------------------

BASE = ["--speed", "2", "--quality", "60"]
SEQUENCE = ["--sequence", "--timescale", "30", "--duration", "3"]
FORCED = (
    ("intra", "photo", BASE, "cfl filter-intra restoration-wiener restoration-sgrproj cdef"),
    ("palette", "screen", BASE + ["--aom", "enable-palette=1", "--aom", "tune-content=screen"], "palette"),
    ("intrabc", "ibc", BASE + ["--aom", "tune-content=screen"], "intrabc"),
    ("delta", "photo", BASE + ["--aom", "tune=iq", "--aom", "delta-lf-mode=1"], "delta-q delta-lf quantizer-matrix"),
    ("qm", "photo", BASE + ["--aom", "enable-qm=1"], "quantizer-matrix"),
    ("lossless", "photo", ["--speed", "2", "--lossless"], "lossless"),
    ("superres", "photo", BASE + ["--superres", "12"], "superres"),
    ("grain", "photo", ["--speed", "6", "--quality", "60", "--aom", "film-grain-test=1"], "film-grain"),
    ("sb128", "photo", BASE + ["--aom", "sb-size=128"], "sb128"),
    ("tiles", "photo", BASE + ["--aom", "tile-columns=1", "--aom", "tile-rows=1", "--aom", "num-tile-groups=2"],
     "tiles tile-groups"),
)
CLAP = "160,1,121,1,0,1,-1,2"


def generated_cases():
    """The generated avif-decode cases: {id, classes, sources, options, post, expect}."""
    rows = []

    def add(case_id, classes, sources, options, post=None, expect="decode", **extra):
        rows.append({"id": f"gen-{case_id}", "classes": classes.split(), "sources": sources, "options": options,
                     "post": post, "expect": expect, **extra})

    for depth in (8, 10, 12):
        for name, source, options, classes in FORCED:
            if source == "photo" and depth > 8:
                source = "photo16"
            layout = "444" if name == "lossless" else "420"
            add(f"{name}-d{depth}", f"tool depth-{depth} layout-{layout} {classes}", [source],
                ["--depth", str(depth), "--yuv", layout] + options)
        add(f"segmentation-d{depth}", f"tool depth-{depth} segmentation sequence",
            ["wide-0", "wide-1"] if depth == 8 else ["photo16", "photo16"],
            ["--depth", str(depth), "--yuv", "420", "--aom", "aq-mode=1", "--keyframe-interval", "1"] + BASE + SEQUENCE)
        for layout in ("400", "422", "444"):
            add(f"layout-{layout}-d{depth}", f"layout depth-{depth} layout-{layout}",
                ["photo" if depth == 8 else "photo16"], ["--depth", str(depth), "--yuv", layout] + BASE)
    for name, source, quality in (("large", "photo-x2", "25"), ("smooth", "smooth", "40")):
        add(f"sb128-{name}-d8", "tool depth-8 layout-420 sb128", [source],
            ["--depth", "8", "--yuv", "420", "--speed", "2", "--quality", quality, "--aom", "sb-size=128"])
        # libaom leaves CDEF off for these stills unless asked; with it on, a 128x128 block's CDEF index covers four
        # 64x64 units.
        add(f"sb128-{name}-cdef-d8", "tool depth-8 layout-420 sb128 cdef", [source],
            ["--depth", "8", "--yuv", "420", "--speed", "2", "--quality", quality, "--aom", "sb-size=128",
             "--aom", "enable-cdef=1"])
    for layout in ("400", "422", "444"):
        add(f"palette-{layout}-d8", f"tool depth-8 layout-{layout} palette", ["screen"],
            ["--depth", "8", "--yuv", layout] + FORCED[1][2])
    add("intrabc-transforms", "tool depth-8 layout-444 intrabc transforms", ["ibc"],
        ["--depth", "8", "--yuv", "444", "--speed", "0", "--quality", "70", "--aom", "tune-content=screen",
         "--aom", "tune=iq"])

    d8 = ["--depth", "8", "--yuv", "420"] + BASE
    add("alpha-d8", "alpha alpha-full", ["rgba"], d8)
    add("alpha-d10", "alpha alpha-full depth-10", ["rgba16"], ["--depth", "10", "--yuv", "420"] + BASE)
    add("alpha-d12", "alpha alpha-full depth-12", ["rgba16"], ["--depth", "12", "--yuv", "444"] + BASE)
    add("alpha-limited", "alpha alpha-limited", ["rgba"], d8, post=("alpha_limited",))
    add("alpha-premultiplied", "alpha alpha-premultiplied", ["rgba"], d8 + ["--premultiply"])
    add("alpha-quality", "alpha", ["rgba"], d8 + ["--quality-alpha", "30"])
    add("alpha-depth-mismatch", "alpha alpha-depth-mismatch", ["rgba"], d8,
        post=("splice_alpha", ["rgba16"], ["--depth", "10", "--yuv", "420"] + BASE), expect=UNSUPPORTED)
    add("alpha-own-transforms", "alpha transform alpha-other-transforms", ["rgba"], d8 + ["--irot", "1"],
        post=("alpha_transform", 2), expect=UNSUPPORTED)
    add("alpha-inherits-transforms", "alpha transform alpha-inherits-transforms", ["rgba"], d8 + ["--irot", "1"],
        post=("alpha_drop_transforms",))

    cells = [f"cell-{i}" for i in range(4)]
    alpha_cells = [f"cell-rgba-{i}" for i in range(4)]
    add("grid", "grid", cells, d8 + ["--grid", "2x2"])
    add("grid-alpha", "grid grid-alpha alpha", alpha_cells, d8 + ["--grid", "2x2"])
    add("grid-overhang", "grid grid-overhang", cells, d8 + ["--grid", "2x2"], post=("grid_overhang", 10, 6))
    add("grid-repeated-dimg", "grid grid-repeated-dimg malformed", cells, d8 + ["--grid", "2x2"],
        post=("grid_repeat",), expect=MALFORMED)
    add("grid-shared-tile", "grid grid-shared-tile unsupported", alpha_cells, d8 + ["--grid", "2x2"],
        post=("grid_share",), expect=UNSUPPORTED)
    add("grid-tile-transform", "grid transform transform-on-tile unsupported", cells, d8 + ["--grid", "2x2"],
        post=("tile_transform",), expect=UNSUPPORTED)
    add("grid-count-mismatch", "grid malformed", cells, d8 + ["--grid", "2x2"], post=("grid_rows", 3),
        expect=MALFORMED)
    add("iden", "iden", ["photo"], d8, post=("iden", None))
    add("iden-irot", "iden transform irot", ["photo"], d8, post=("iden", 1))
    add("iden-source-transform", "iden transform transform-on-iden-source unsupported", ["photo"],
        d8 + ["--irot", "1"], post=("iden", None), expect=UNSUPPORTED)

    add("clap", "transform clap", ["photo"], d8 + ["--clap", CLAP])
    add("clap-invalid", "transform clap malformed", ["photo"], d8 + ["--clap", "160,1,120,1,1,1,-1,2"],
        expect=MALFORMED)
    for angle in (1, 2, 3):
        add(f"irot-{angle}", "transform irot", ["photo"], d8 + ["--irot", str(angle)])
    for axis in (0, 1):
        add(f"imir-{axis}", "transform imir", ["photo"], d8 + ["--imir", str(axis)])
    add("clap-irot-imir", "transform clap irot imir", ["photo"], d8 + ["--clap", CLAP, "--irot", "1", "--imir", "0"])
    add("transform-wrong-order", "transform transform-wrong-order unsupported", ["photo"],
        d8 + ["--irot", "1", "--imir", "0"], post=("swap_transforms",), expect=UNSUPPORTED)

    frames = [f"frame-{i}" for i in range(3)]
    add("sequence-intra-alpha", "sequence sequence-intra alpha brand-avis", [f"frame-rgba-{i}" for i in range(3)],
        d8 + SEQUENCE + ["--keyframe-interval", "1"])
    add("sequence-loop", "sequence sequence-loop brand-avis", frames,
        d8 + SEQUENCE + ["--keyframe-interval", "1", "--repetition", "2"])
    add("sequence-brand-avif", "sequence brand-avif", frames, d8 + SEQUENCE + ["--keyframe-interval", "1"],
        post=("major", "avif"))
    add("sequence-brand-mif1", "sequence brand-mif1", frames, d8 + SEQUENCE + ["--keyframe-interval", "1"],
        post=("major", "mif1"))
    add("sequence-inter", "sequence sequence-inter", frames, d8 + SEQUENCE)
    add("sequence-d12-444", "sequence sequence-intra depth-12 layout-444", [f"frame16-{i}" for i in range(3)],
        ["--depth", "12", "--yuv", "444"] + BASE + SEQUENCE + ["--keyframe-interval", "1"])

    add("truncated-half", "malformed", ["photo"], d8, post=("truncate", 0.5), expect=MALFORMED)
    add("truncated-tail", "malformed", ["photo"], d8, post=("truncate", -16), expect=MALFORMED)
    add("box-size-past-end", "malformed", ["photo"], d8, post=("meta_size", 4096), expect=MALFORMED)
    add("iloc-past-end", "malformed", ["photo"], d8, post=("iloc_length", 4096), expect=MALFORMED)
    add("missing-ispe", "malformed", ["photo"], d8, post=("drop_prop", "ispe"), expect=MALFORMED)
    add("missing-av1c", "malformed", ["photo"], d8, post=("drop_prop", "av1C"), expect=MALFORMED)
    add("pitm-missing-item", "malformed", ["photo"], d8, post=("primary", 99), expect=MALFORMED)
    add("av1-truncated", "malformed", ["photo"], d8, post=("cut_payload", 0.6), expect=MALFORMED)
    add("primary-hvc1", "unsupported", ["photo"], d8, post=("item_type", "hvc1"), expect=UNSUPPORTED)
    add("iovl", "unsupported", ["photo"], d8, post=("iovl",), expect=UNSUPPORTED)
    add("essential-unknown", "unsupported", ["photo"], d8, post=("essential_unknown",), expect=UNSUPPORTED)
    add("inter-item", "unsupported", frames, d8 + SEQUENCE, post=("inter_item",), expect=UNSUPPORTED)
    add("item-frame-cap", "limit frame-cap", ["photo"], d8, post=("over_cap_item",), expect=LIMIT)
    return rows


def heif_of(data):
    return Heif.read(data)


def payload_of_av1(heif, item):
    return heif.items[item]["payload"]


def set_alpha_range(payload, full):
    """The payload with its sequence header's color_range set: a header rewrite that changes no tile parsing."""
    out, done = bytearray(), False
    for obu in av1_headers.split_obus(payload):
        data = obu["payload"]
        if obu["type"] == av1_headers.OBU_SEQUENCE_HEADER and not done:
            values = av1_headers.parse_sequence(data)
            values["color_range"] = 1 if full else 0
            data = av1_headers.write_sequence(values)
            if av1_headers.parse_sequence(data)["color_range"] != (1 if full else 0):
                raise CorpusError("the alpha range rewrite did not land")
            done = True
        out += av1_headers.obu(obu["type"], data, obu.get("temporal_id", 0), obu.get("spatial_id", 0),
                               extension=obu.get("extension", False))
    if not done:
        raise CorpusError("the alpha payload has no sequence header")
    return bytes(out)


def post_process(data, post, context):
    """Applies a generated case's rewrite to the encoded file's bytes."""
    if not post:
        return data
    kind, args = post[0], post[1:]
    if kind == "truncate":
        cut = int(len(data) * args[0]) if args[0] > 0 else len(data) + args[0]
        return data[:cut]
    if kind == "major":
        if data[4:8] != b"ftyp":
            raise CorpusError("the file does not start with ftyp")
        return data[:8] + args[0].encode() + data[12:]
    if kind == "meta_size":
        meta = av1_headers.child(data, 0, len(data), "meta")
        at = meta[0] - 8
        return data[:at] + struct.pack(">I", struct.unpack_from(">I", data, at)[0] + args[0]) + data[at + 4:]
    heif = heif_of(data)
    primary = heif.primary
    alpha = (alpha_items(heif, primary) or [None])[0]
    if kind == "alpha_limited":
        heif.items[alpha]["payload"] = set_alpha_range(heif.items[alpha]["payload"], full=False)
    elif kind == "splice_alpha":
        other = heif_of(context["encode"](args[0], args[1]))
        other_alpha = alpha_items(other, other.primary)[0]
        heif.items[alpha] = other.items[other_alpha]
    elif kind == "alpha_transform":
        heif.items[alpha]["props"] = [(p, e) for p, e in heif.items[alpha]["props"] if p[4:8] != b"irot"]
        heif.items[alpha]["props"].append((irot_box(args[0]), True))
    elif kind == "alpha_drop_transforms":
        heif.items[alpha]["props"] = [(p, e) for p, e in heif.items[alpha]["props"]
                                      if p[4:8].decode() not in TRANSFORMS]
    elif kind == "grid_overhang":
        grid = parse_grid(heif.items[primary]["payload"])
        width, height = grid["outputWidth"] - args[0], grid["outputHeight"] - args[1]
        heif.items[primary]["payload"] = grid_payload(grid["rows"], grid["columns"], width, height)
        heif.items[primary]["props"] = [(ispe_box(width, height) if p[4:8] == b"ispe" else p, e)
                                        for p, e in heif.items[primary]["props"]]
    elif kind == "grid_repeat":
        heif.refs = [(k, s, [t[0]] + t[:1] + t[2:] if k == "dimg" and s == primary else t) for k, s, t in heif.refs]
    elif kind == "grid_share":
        tiles = heif.targets("dimg", primary)
        heif.refs = [(k, s, [tiles[0]] + t[1:] if k == "dimg" and s == alpha else t) for k, s, t in heif.refs]
    elif kind == "tile_transform":
        tile = heif.targets("dimg", primary)[0]
        heif.items[tile]["props"].append((irot_box(1), True))
    elif kind == "grid_rows":
        grid = parse_grid(heif.items[primary]["payload"])
        heif.items[primary]["payload"] = grid_payload(args[0], grid["columns"], grid["outputWidth"],
                                                      grid["outputHeight"])
    elif kind == "iden":
        new = heif.next_id()
        keep = [(p, e) for p, e in heif.items[primary]["props"] if p[4:8].decode() in ("ispe", "pixi", "colr")]
        if args[0] is not None:
            keep.append((irot_box(args[0]), True))
        heif.items[new] = {"type": "iden", "name": "", "hidden": False, "payload": b"", "props": keep}
        heif.items[primary]["hidden"] = True
        heif.refs.append(("dimg", new, [primary]))
        heif.refs = [(k, new if s == primary and k != "dimg" else s, t) for k, s, t in heif.refs]
        heif.refs = [(k, s, [new if x == primary and k != "dimg" else x for x in t]) for k, s, t in heif.refs]
        heif.primary = new
    elif kind == "swap_transforms":
        props = heif.items[primary]["props"]
        at = [i for i, (p, _) in enumerate(props) if p[4:8].decode() in ("irot", "imir")]
        props[at[0]], props[at[1]] = props[at[1]], props[at[0]]
    elif kind == "drop_prop":
        heif.items[primary]["props"] = [(p, e) for p, e in heif.items[primary]["props"] if p[4:8] != args[0].encode()]
    elif kind == "primary":
        heif.primary = args[0]
    elif kind == "cut_payload":
        payload = heif.items[primary]["payload"]
        heif.items[primary]["payload"] = payload[:int(len(payload) * args[0])]
    elif kind == "item_type":
        heif.items[primary]["type"] = args[0]
    elif kind == "iovl":
        new = heif.next_id()
        width, height = ispe_of(heif, primary)
        heif.items[new] = {"type": "iovl", "name": "", "hidden": False,
                           "payload": bytes([0, 0]) + b"\0\0" * 4 + struct.pack(">HHhh", width, height, 0, 0),
                           "props": [(ispe_box(width, height), False)]}
        heif.items[primary]["hidden"] = True
        heif.refs.append(("dimg", new, [primary]))
        heif.primary = new
    elif kind == "essential_unknown":
        heif.items[primary]["props"].append((box("abcd", b"\0\0\0\0"), True))
    elif kind == "inter_item":
        samples = [p for n, p in av1_headers.avif_payloads(data) if n.startswith("track-")]
        heif.moov = None
        heif.major = "avif"
        heif.compatible = ["avif", "mif1", "miaf"]
        heif.items[primary]["payload"] = samples[0] + samples[1]
    elif kind == "over_cap_item":
        heif.items[primary]["payload"] = context["over_cap_unit"]()
        heif.items[primary]["props"] = [(p, e) for p, e in heif.items[primary]["props"] if p[4:8] != b"av1C"] + [
            (context["over_cap_av1c"](), True)]
        width, height = context["over_cap_size"]
        heif.items[primary]["props"] = [(ispe_box(width, height) if p[4:8] == b"ispe" else p, e)
                                        for p, e in heif.items[primary]["props"]]
    elif kind == "iloc_length":
        written = heif.write()
        return patch_iloc_length(written, primary, args[0])
    else:
        raise CorpusError(f"unknown rewrite {kind}")
    if heif.moov is not None:
        raise CorpusError(f"{kind}: the rewrite needs a still")
    return heif.write()


def patch_iloc_length(data, item, extra):
    """The written file with item's single extent length grown by extra (Heif.write's iloc layout: version 0, 4-byte
    offsets and lengths, no base offset)."""
    meta = av1_headers.child(data, 0, len(data), "meta")
    iloc = av1_headers.child(data, meta[0] + 4, meta[1], "iloc")
    at = iloc[0] + 4 + 2
    count = struct.unpack_from(">H", data, at)[0]
    at += 2
    for _ in range(count):
        item_id = struct.unpack_from(">H", data, at)[0]
        if item_id == item:
            length_at = at + 2 + 2 + 2 + 4
            length = struct.unpack_from(">I", data, length_at)[0]
            return data[:length_at] + struct.pack(">I", length + extra) + data[length_at + 4:]
        at += 14
    raise CorpusError("iloc names no such item")


# -- Streams ------------------------------------------------------------------------------------------------------

def track_samples(data):
    return [payload for name, payload in av1_headers.avif_payloads(data) if name.startswith("track-")]


def first_track_samples(data):
    names = [(n, p) for n, p in av1_headers.avif_payloads(data) if n.startswith("track-")]
    first = names[0][0].rsplit("-", 1)[0] if names else None
    return [p for n, p in names if n.rsplit("-", 1)[0] == first]


class Encoder:
    def __init__(self, tools, sources, work):
        self.tools, self.sources, self.work, self.count = tools, sources, work, 0

    def __call__(self, names, options):
        self.count += 1
        out = os.path.join(self.work, f"encode-{self.count}.avif")
        self.tools.encode_file(out, [self.sources[n] for n in names], options)
        with open(out, "rb") as f:
            return f.read()


def composed_streams(encode, work):
    """{id: (ivf bytes, classes, recipe)}: av1_headers.py compositions of all-intra sequence frames."""
    d8 = ["--depth", "8", "--yuv", "420"] + BASE + SEQUENCE + ["--keyframe-interval", "1"]
    plain = first_track_samples(encode([f"frame-{i}" for i in range(4)], d8))
    segmented = first_track_samples(encode(["wide-0", "wide-1"], d8 + ["--aom", "aq-mode=1"]))
    folder = os.path.join(work, "compose")
    os.makedirs(folder, exist_ok=True)
    for i, sample in enumerate(plain):
        with open(os.path.join(folder, f"s{i}.obu"), "wb") as f:
            f.write(sample)
    for i, sample in enumerate(segmented):
        with open(os.path.join(folder, f"g{i}.obu"), "wb") as f:
            f.write(sample)
    s = lambda i, **k: {"frame": f"s{i}.obu", "unit": 0, **k}  # noqa: E731
    recipes = {
        "compose-hidden-show-existing": ("hidden-frame show-existing intra-only", [
            [s(0)], [s(1, hidden=0x02), {"show_existing": 1}], [s(2, hidden=0x04), s(3, hidden=0x08),
                                                                {"show_existing": 2}], [{"show_existing": 3}]]),
        "compose-key-after-hidden": ("hidden-frame key-after-hidden intra-only", [
            [s(0)], [s(1, hidden=0x02), s(2)], [s(3)]]),
        "compose-frame-cap": ("frame-cap limit", [
            [s(0)], [s(1 + i % 3, hidden=1 << i) for i in range(8)] + [{"show_existing": 7}]]),
        "compose-loop-filter-deltas": ("loop-filter-deltas", [
            [s(0, loop_filter_deltas={"ref": [3, 0, 0, 0, -2, 0, -1, -1], "mode": [2, -1]})],
            [s(1, loop_filter_deltas={"ref": [-4, 0, 0, 0, -1, 0, -1, -1], "mode": [0, 3]})]]),
    }
    out = {}
    for case_id, (classes, units) in recipes.items():
        out[case_id] = (compose_file(folder, case_id, {"units": units}), classes.split(), {"units": units})
    # Segment features that change no parsing: ALT_Q and ALT_LF on segments the frame already codes.
    record = av1_headers.read_record(os.path.join(folder, "g0.obu"))
    frame = record["frames"][0]
    last = frame["LastActiveSegId"]
    features = {}
    for segment in range(last + 1):
        enabled = frame["FeatureEnabled"][segment]
        data = frame["FeatureData"][segment]
        change = {}
        if enabled[0] and data[0] + 6 <= 255 and data[0] + frame["base_q_idx"] + 6 > 0:
            change["0"] = data[0] + 6
        change["1"] = 5 + segment
        features[str(segment)] = change
    for attempt in (features, {k: {"1": v["1"]} for k, v in features.items()}):
        units = [[{"frame": "g0.obu", "unit": 0, "segment_features": attempt}],
                 [{"frame": "g1.obu", "unit": 0, "segment_features": attempt}]]
        try:
            out["compose-segment-features"] = (compose_file(folder, "compose-segment-features", {"units": units}),
                                               ["segment-features"], {"units": units})
            break
        except av1_headers.HeaderError:
            continue
    else:
        raise CorpusError("no segment-feature change composes")
    return out


def compose_file(folder, name, recipe):
    path = os.path.join(folder, f"{name}.json")
    with open(path, "w", encoding="utf-8") as f:
        json.dump(recipe, f)
    units, (width, height) = av1_headers.compose(recipe, folder)
    ivf = os.path.join(folder, f"{name}.ivf")
    av1_headers.write_ivf(ivf, units, width, height)
    with open(ivf, "rb") as f:
        return f.read()


def sequence_streams(encode):
    """{id: (ivf bytes, classes)}: all-intra sequences at each depth and layout, as IVF."""
    out = {}
    for depth in (8, 10, 12):
        for layout in ("400", "420", "422", "444"):
            sources = [f"frame{'16' if depth > 8 else ''}-{i}" for i in range(3)]
            samples = first_track_samples(encode(sources, ["--depth", str(depth), "--yuv", layout] + BASE + SEQUENCE
                                                 + ["--keyframe-interval", "1"]))
            out[f"sequence-{layout}-d{depth}"] = (ivf_bytes(samples), ["sequence", f"depth-{depth}", f"layout-{layout}"])
    return out


def ivf_bytes(units, width=0, height=0):
    header = b"DKIF" + struct.pack("<HH4sHHIIII", 0, 32, b"AV01", width, height, 30, 1, len(units), 0)
    return header + b"".join(struct.pack("<IQ", len(u), i) + u for i, u in enumerate(units))


def ivf_prefix(data, keep):
    """The IVF file's first keep frames, its header's frame count set to keep (generate.py's materialize does the
    same)."""
    header_size = struct.unpack_from("<H", data, 6)[0]
    at, frames = header_size, []
    while at + 12 <= len(data) and len(frames) < keep:
        size = struct.unpack_from("<I", data, at)[0]
        frames.append(data[at:at + 12 + size])
        at += 12 + size
    header = bytearray(data[:header_size])
    struct.pack_into("<I", header, 24, len(frames))
    return bytes(header) + b"".join(frames)


# -- External files -----------------------------------------------------------------------------------------------

def libavif_licences(readme):
    """{file name or glob: licence id} from libavif's tests/data/README.md."""
    import fnmatch  # noqa: F401
    out, current = {}, []
    for line in readme.splitlines():
        if line.startswith("#"):
            current = []
            if "File [" in line or line.startswith("#### File [") or line.startswith("### File ["):
                name = line.split("[", 1)[1].split("]", 1)[0]
                current = [name]
            elif line.startswith("## Files ") and "*" in line:
                current = [g.strip() for g in line[len("## Files "):].replace(" and ", ",").split(",")]
            continue
        if line.startswith("License:") and current:
            text = line[len("License:"):].strip()
            licence = ("BSD-2-Clause" if "same as libavif" in text
                       else "Kodak-unrestricted" if "Eastman Kodak" in text
                       else "CC-BY-NC-2.5" if "NonCommercial 2.5" in text
                       else "CC-BY-3.0" if "creativecommons.org/licenses/by/3.0" in text
                       else "CC-BY-4.0" if "creativecommons.org/licenses/by/4.0" in text
                       else "Signature-Edits" if "Signature Edits" in text or "weld_16bit.png" in text
                       else "unknown: " + text[:80])
            for name in current:
                out[name] = licence
    return out


def licence_for(name, table):
    import fnmatch
    if name in table:
        return table[name]
    for pattern, licence in table.items():
        if "*" in pattern and fnmatch.fnmatch(name, pattern):
            return licence
    return "unknown: no README entry"


AV1_AVIF_LICENCES = {
    "Netflix": "CC-BY-NC-ND-4.0",
    "Microsoft": "unknown: testFiles/Microsoft/ReadMe.md defers to each file's Exif, which grants no licence",
    "Apple": "CC-BY-SA-4.0",
    "Link-U": "CC-BY-SA-4.0",
}
XIPH_LICENCES = {"tiger_3layer_1res.avif": "CC-BY-SA-3.0", "tiger_3layer_3res.avif": "CC-BY-SA-3.0",
                 "fruits_2layer_thumbsize.avif": "CC-BY-3.0", "quebec_3layer_op2.avif": "CC-BY-SA-3.0",
                 "abandoned_filmgrain.avif": "CC-BY-SA-3.0"}


def external_files(pins):
    """[(id, local path, origin, licence, fetch)] of every external AVIF file."""
    out = []
    data_dir = libavif_data_dir(pins)
    with open(os.path.join(data_dir, "README.md"), encoding="utf-8") as f:
        table = libavif_licences(f.read())
    libavif = pins["libavif"]
    top = os.path.basename(avif_build.source_dir("libavif", pins))
    member_top = archive_top(libavif)
    for dirpath, _, files in sorted(os.walk(data_dir)):
        for name in sorted(files):
            if not name.endswith(".avif"):
                continue
            path = os.path.join(dirpath, name)
            relative = os.path.relpath(path, data_dir).replace(os.sep, "/")
            case_id = "libavif-" + relative.replace("/", "-")[:-5]
            fetch = {"url": libavif["url"], "sha256": libavif["sha256"],
                     "member": f"{member_top}/tests/data/{relative}"}
            out.append((case_id, path, f"libavif {libavif['version']} tests/data/{relative}",
                        licence_for(name, table), fetch))
    del top
    pin = corpus_pins(pins)["av1-avif"]
    tree = av1_avif_tree(pin)
    for path, (blob, size) in sorted(tree.items()):
        if not path.startswith("testFiles/") or not path.endswith(".avif"):
            continue
        folder = path.split("/")[1]
        licence = XIPH_LICENCES.get(os.path.basename(path)) if folder == "Xiph" else AV1_AVIF_LICENCES.get(folder)
        url = pin["raw"].format(commit=pin["commit"], path=path)
        local, digest = fetch_checked(url, git_blob_check(blob))
        case_id = "av1avif-" + path[len("testFiles/"):-5].replace("/", "-")
        out.append((case_id, local, f"AOMediaCodec/av1-avif {pin['commit'][:12]} {path}",
                    licence or "unknown: no licence file", {"url": url, "sha256": digest}))
    return out


def archive_top(pin):
    path = generate.fetch(pin)
    with tarfile.open(path) as tar:
        first = tar.next()
        return first.name.split("/")[0]


def committable(licence):
    return licence in ALLOWED_LICENCES


# -- Writing the corpora ------------------------------------------------------------------------------------------

def reference_versions(pins):
    return {"libavif": pins["libavif"]["version"], "libaom": pins["libaom"]["version"],
            "dav1d": pins["dav1d"]["version"]}


def avif_row(case_id, file_name, data, analysis, origin, licence, classes, extra=None):
    row = {"id": case_id, "file": f"cases/{file_name}", "sha256": sha256_bytes(data), "bytes": len(data),
           "origin": origin, "licence": licence, "classes": classes}
    row.update(extra or {})
    row.update(analysis)
    return row


def build_avif_decode(tools, pins, work, include_external=True):
    """(commit rows with their bytes, nightly rows, placed-elsewhere list, payload streams by case id, composed
    streams, excluded external files)."""
    sources = write_sources(work)
    encode = Encoder(tools, sources, os.path.join(work, "encode"))
    os.makedirs(encode.work, exist_ok=True)
    composed = composed_streams(encode, work)
    cap_ivf = composed["compose-frame-cap"][0]
    cap_units = av1_headers.read_units(write_temp(work, "cap.ivf", cap_ivf))
    first_sample = first_track_samples(encode([f"frame-{i}" for i in range(4)],
                                              ["--depth", "8", "--yuv", "420"] + BASE + SEQUENCE
                                              + ["--keyframe-interval", "1"]))
    still = Heif.read(encode(["frame-0"], ["--depth", "8", "--yuv", "420"] + BASE))
    context = {
        "encode": encode,
        "over_cap_unit": lambda: cap_units[0] + cap_units[1],
        "over_cap_av1c": lambda: still.prop(still.primary, "av1C"),
        "over_cap_size": ispe_of(still, still.primary),
    }
    del first_sample
    commit, nightly, elsewhere, streams, excluded = [], [], [], {}, []
    for case in generated_cases():
        data = post_process(encode(case["sources"], case["options"]), case["post"], context)
        path = write_temp(work, f"{case['id']}.avif", data)
        analysis, payload_streams, _ = analyse_avif(tools, path, work)
        got = analysis["expected"]
        want = case["expect"]
        if (want == "decode") != (got["outcome"] == "decode") or (want != "decode" and got.get("exception") != want):
            raise CorpusError(f"{case['id']}: the ruling is {got} ({analysis['ruling']}); the case was written to be "
                              f"{want}")
        recipe = {"sources": case["sources"], "options": case["options"]}
        if case["post"]:
            recipe["rewrite"] = list(case["post"][:1]) + [a for a in case["post"][1:] if not callable(a)]
        row = avif_row(case["id"], f"{case['id']}.avif", data, analysis, "generated", "generated", case["classes"],
                       {"recipe": recipe})
        commit.append((row, data))
        streams[case["id"]] = payload_streams
    if include_external:
        for case_id, path, origin, licence, fetch in external_files(pins):
            with open(path, "rb") as f:
                data = f.read()
            classes = ["external"]
            try:
                analysis, payload_streams, _ = analyse_avif(tools, path, work)
            except DecoderDisagreement as e:
                excluded.append({"id": case_id, "origin": origin, "licence": licence,
                                 "reason": f"no reference: {e}"})
                continue
            if not analysis["expected"]["outcome"] == "decode":
                classes.append("malformed" if analysis["expected"].get("exception") == MALFORMED else "unsupported")
            row = avif_row(case_id, f"{case_id}.avif", data, analysis, origin, licence, classes)
            if committable(licence) and len(data) <= COMMIT_FILE_CAP:
                commit.append((row, data))
                streams[case_id] = payload_streams
            else:
                reason = (f"licence {licence} does not allow redistribution with commercial use"
                          if not committable(licence) else f"{len(data)} bytes, above the commit set's per-file cap")
                row["fetch"] = fetch
                nightly.append(row)
                elsewhere.append({"id": case_id, "origin": origin, "licence": licence, "bytes": len(data),
                                  "corpus": "avif-decode-full", "reason": reason})
    return commit, nightly, elsewhere, streams, composed, excluded


def write_temp(work, name, data):
    path = os.path.join(work, "files", name)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(data)
    return path


def stream_row(case_id, file_name, data, analysis, origin, licence, classes, extra=None):
    expected, why = stream_expected(analysis)
    row = {"id": case_id, "file": f"cases/{file_name}", "sha256": sha256_bytes(data), "bytes": len(data),
           "origin": origin, "licence": licence, "classes": classes, **(extra or {}),
           "expected": expected, "ruling": why, "frames": analysis["frames"], "uses": analysis["uses"]}
    if analysis["error"]:
        row["error"] = analysis["error"]
    if analysis.get("reference"):
        row["reference"] = analysis["reference"]
    return row


def build_streams(tools, work, avif_rows, streams, composed, encode):
    rows = []
    for case_id, (data, classes, recipe) in sorted(composed.items()):
        path = write_temp(work, f"{case_id}.ivf", data)
        rows.append((stream_row(case_id, f"{case_id}.ivf", data, analyse_stream(tools, path, work), "generated",
                                "generated", classes, {"recipe": recipe}), data))
    for case_id, (data, classes) in sorted(sequence_streams(encode).items()):
        path = write_temp(work, f"{case_id}.ivf", data)
        rows.append((stream_row(case_id, f"{case_id}.ivf", data, analyse_stream(tools, path, work), "generated",
                                "generated", classes), data))
    for row in avif_rows:
        for name, path in streams.get(row["id"], []):
            with open(path, "rb") as f:
                data = f.read()
            item_id = f"{row['id']}--{name.rsplit('.', 1)[0]}"
            file_name = f"items/{row['id']}--{name}"
            rows.append((stream_row(item_id, file_name, data, analyse_stream(tools, path, work),
                                    f"{name} of avif-decode's {row['id']}", row["licence"], ["item"]), data))
    return rows


def build_vectors(tools, pins, work):
    """(rows, excluded): every libaom 3.14.1 test vector up to its first inter frame (at least one unit), for
    av1-streams-full."""
    sha1s = libaom_vector_sha1s(pins)
    base = corpus_pins(pins)["aom-test-data"]["url"]
    rows, excluded = [], []
    for name in libaom_vector_names(pins):
        if not name.endswith(".ivf"):
            excluded.append({"file": name, "reason": "a Matroska file; av1_headers.py and avif_reference read IVF"})
            continue
        path, digest = fetch_checked(base.format(name=name), sha1_check(sha1s[name]))
        md5_path, _ = fetch_checked(base.format(name=name + ".md5"), sha1_check(sha1s[name + ".md5"]))
        with open(path, "rb") as f:
            data = f.read()
        record = av1_headers.read_record(path)
        inter = [f["unit"] for f in record["frames"] if f.get("inter")]
        # The spatial-layer vectors hold an inter frame in their first unit: that unit alone is a refusal case.
        keep = max(min(inter), 1) if inter else len(av1_headers.read_units(path))
        cut = ivf_prefix(data, keep)
        local = write_temp(work, name, cut)
        analysis = analyse_stream(tools, local, work)
        with open(md5_path, encoding="utf-8") as f:
            md5s = [line.split()[0] for line in f if line.strip()]
        shown = [fr.get("frameAomMd5", fr["frame"]) for fr in analysis["frames"]]
        if analysis["frames"] and shown != md5s[:len(shown)]:
            raise CorpusError(f"{name}: the decoders' frames differ from its .md5 file")
        classes = ["vector"] + ([f"depth-{10 if 'b10' in name else 8}"])
        rows.append(stream_row(name[:-4], name, cut, analysis, f"libaom {pins['libaom']['version']} test vector {name}",
                               "unknown: the aom-test-data bucket and libaom state no licence for test data", classes,
                               {"fetch": {"url": base.format(name=name), "sha256": digest, "units": keep},
                                "vectorMd5": md5s[:len(shown)], "vectorFrames": len(md5s)}))
    return rows, excluded


def differences(rows):
    return [{"id": r["id"], "difference": r["difference"], "ruling": r["ruling"]} for r in rows if "difference" in r]


def write_corpus(out, name, rows_with_data, source):
    os.makedirs(out, exist_ok=True)
    total = 0
    for row, data in rows_with_data:
        if data is None:
            continue
        path = os.path.join(out, row["file"])
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as f:
            f.write(data)
        total += len(data)
    if source.get("set") == "commit" and total > COMMIT_BYTE_CAP:
        raise CorpusError(f"{name}: {total} bytes, above the commit cap {COMMIT_BYTE_CAP}")
    rows = [row for row, _ in rows_with_data]
    write_json(os.path.join(out, "source.json"), {**source, "bytes": total if source.get("set") == "commit" else None,
                                                  "differences": differences(rows)})
    write_json(os.path.join(out, "cases.json"), {"schemaVersion": 1, "cases": sorted(rows, key=lambda r: r["id"])})
    print(f"{name}: {len(rows)} cases, {total} bytes written")


def source_common(pins, corpus_set):
    return {"set": corpus_set, "generator": "tools/conformance/avif_decode_generate.py",
            "reference": reference_versions(pins), "licences": ALLOWED_LICENCES}


def generate_all(out, names, root):
    pins = avif_build.load_pins()
    tools = Tools(pins)
    with tempfile.TemporaryDirectory(prefix="avif-decode-") as work:
        commit, nightly, elsewhere, streams, composed, excluded = build_avif_decode(tools, pins, work)
        if "avif-decode" in names:
            write_corpus(os.path.join(out, "avif-decode"), "avif-decode", commit, {
                **source_common(pins, "commit"), "byteCap": COMMIT_BYTE_CAP, "fileCap": COMMIT_FILE_CAP,
                "libavif": {"version": pins["libavif"]["version"], "url": pins["libavif"]["url"],
                            "sha256": pins["libavif"]["sha256"], "files": "tests/data/**/*.avif"},
                "av1Avif": corpus_pins(pins)["av1-avif"], "placedElsewhere": elsewhere, "excluded": excluded})
        if "avif-decode-full" in names:
            write_corpus(os.path.join(out, "avif-decode-full"), "avif-decode-full", [(r, None) for r in nightly], {
                **source_common(pins, "nightly"), "fetched": True,
                "note": "only source.json and cases.json are committed; generate.py avif-decode-full --materialize "
                        "fetches each case by its row's fetch pin and checks its sha256"})
        if "av1-streams" in names:
            encode = Encoder(tools, write_sources(os.path.join(work, "streams")), os.path.join(work, "streams-encode"))
            os.makedirs(encode.work, exist_ok=True)
            rows = build_streams(tools, work, [r for r, _ in commit], streams, composed, encode)
            write_corpus(os.path.join(out, "av1-streams"), "av1-streams", rows, {
                **source_common(pins, "commit"),
                "excluded": [{"set": "libaom 3.14.1 test vectors",
                              "reason": "no licence is stated for libaom's test data (the aom-test-data bucket, "
                                        "libaom's README and test/test-data.sha1 name none), so D13 keeps them out of "
                                        "the commit set; av1-streams-full fetches them for the nightly"}]})
        if "av1-streams-full" in names:
            rows, excluded = build_vectors(tools, pins, work)
            excluded.append({"set": "Argon Streams AV1 v2.1.1 (argon_coveragetool_av1_base_and_extended_profiles_"
                                    "v2.1.1.zip, 7 GB, on AOM's verification-tool page)",
                             "reason": "no licence grant: the package's README carries only a copyright notice and "
                                       "gitlab.com/AOMediaCodec/argon-streams has no licence file (read 2026-12-16)"})
            write_corpus(os.path.join(out, "av1-streams-full"), "av1-streams-full", [(r, None) for r in rows], {
                **source_common(pins, "nightly"), "fetched": True,
                "aomTestData": corpus_pins(pins)["aom-test-data"], "excluded": excluded,
                "note": "each libaom test vector up to its first inter frame; its frames' MD5s equal the first lines of "
                        "its .md5 file (vectorMd5)"})


# -- Materializing a fetched corpus -------------------------------------------------------------------------------

def materialize(name, target, root):
    """Fetches every case of a fetched corpus (cases.json rows with a "fetch" pin) into target, checked by sha256."""
    with open(os.path.join(root, name, "cases.json"), encoding="utf-8") as f:
        rows = json.load(f)["cases"]
    count = 0
    for row in rows:
        fetch = row.get("fetch")
        if not fetch:
            continue
        archive = generate.fetch({"url": fetch["url"], "sha256": fetch["sha256"]})
        if "member" in fetch:
            with tarfile.open(archive) as tar:
                data = tar.extractfile(fetch["member"]).read()
        else:
            with open(archive, "rb") as f:
                data = f.read()
        if "units" in fetch:
            data = ivf_prefix(data, fetch["units"])
        if sha256_bytes(data) != row["sha256"]:
            raise CorpusError(f"{row['file']} has sha256 {sha256_bytes(data)}, cases.json says {row['sha256']}")
        destination = os.path.join(target, row["file"])
        os.makedirs(os.path.dirname(destination), exist_ok=True)
        with open(destination, "wb") as f:
            f.write(data)
        count += 1
    print(f"::notice::materialized {count} files of {name} into {target}")


def main(argv):
    parser = argparse.ArgumentParser(prog="avif_decode_generate.py")
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--corpus", choices=CORPORA + ("all",))
    mode.add_argument("--materialize", nargs=2, metavar=("NAME", "DIR"))
    mode.add_argument("--inputs", choices=CORPORA)
    parser.add_argument("--out")
    parser.add_argument("--root", default=DEFAULT_ROOT)
    args = parser.parse_args(argv)
    if args.inputs:
        print(avif_generate.PHOTO)
        return 0
    if args.materialize:
        materialize(args.materialize[0], args.materialize[1], args.root)
        return 0
    if not args.out:
        parser.error("--corpus needs --out")
    out = os.path.abspath(args.out)
    names = CORPORA if args.corpus == "all" else (args.corpus,)
    if args.corpus == "all":
        generate_all(out, names, args.root)
        return 0
    if os.path.lexists(out):
        raise CorpusError(f"out-dir exists: {out}")
    with tempfile.TemporaryDirectory(prefix="avif-decode-out-") as staging:
        generate_all(staging, names, args.root)
        shutil.copytree(os.path.join(staging, args.corpus), out)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv[1:]))
    except (generate.GenerateError, OSError, ValueError, KeyError, subprocess.TimeoutExpired) as error:
        print(f"::error::{error}", file=sys.stderr)
        sys.exit(1)
