#!/usr/bin/env python3
"""Prototypes of the metadata module's three riskiest rewrites (spec section 10, step 1), judged by the references.

metadata_spike.py exif-grow SRC OUT --artist TEXT
metadata_spike.py heif-shift SRC OUT --grow N --artist TEXT
metadata_spike.py jxl-splice HEADER_SRC FRAMES_SRC OUT
metadata_spike.py jxl-splice --offset FILE TWIN SIBLING

exif-grow copies the first EXIF APP1's IFD0, with Artist set, to the end of its TIFF block and repoints the header:
every other byte keeps its offset, so absolute-offset maker notes stay valid (spec section 3, KeepBase).
heif-shift grows the top-level meta box by a free box of N bytes, shifts every file offset behind it, and moves the
Exif item, with Artist set the same way, into a new mdat at the end.
jxl-splice writes HEADER_SRC's headers and ICC stream before FRAMES_SRC's frames. Both are lossless bare codestreams
encoded with metadata_tools.json's jxlSplice settings; the twins and siblings that bound each first-frame offset are
re-encoded from their decoded samples. --offset prints FILE's first-frame offset, given TWIN (FILE's samples under
another profile) and SIBLING (other samples under FILE's profile).

Each command exits 0 after writing OUT (or printing the offset) and 1 with a message on a refusal.
"""

import argparse
import os
import struct
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

from generate import GenerateError, metadata_pins, metadata_tools  # noqa: E402

ARTIST = 0x013B
ASCII = 2
APP1_MAX_DATA = 65533
TOOL_TIMEOUT_SECONDS = 300


class Refusal(Exception):
    pass


# EXIF ----------------------------------------------------------------------------------------------------------


def tiff_order(tiff):
    if tiff[:4] == b"II*\0":
        return "<"
    if tiff[:4] == b"MM\0*":
        return ">"
    raise Refusal("the EXIF block has no TIFF header")


def grow_tiff(tiff, artist):
    """The TIFF block with a copy of IFD0, Artist set, appended after its end and the header repointed to it."""
    order = tiff_order(tiff)
    (ifd0,) = struct.unpack_from(order + "I", tiff, 4)
    if ifd0 + 2 > len(tiff):
        raise Refusal(f"IFD0 at {ifd0} is past the block's end")
    (count,) = struct.unpack_from(order + "H", tiff, ifd0)
    end = ifd0 + 2 + 12 * count
    if end + 4 > len(tiff):
        raise Refusal("IFD0 runs past the block's end")
    entries = {}
    for i in range(count):
        raw = tiff[ifd0 + 2 + 12 * i:ifd0 + 14 + 12 * i]
        entries[struct.unpack_from(order + "H", raw)[0]] = raw
    (next_ifd,) = struct.unpack_from(order + "I", tiff, end)

    value = artist.encode("ascii") + b"\0"
    start = len(tiff) + (len(tiff) & 1)
    directory = start
    value_at = directory + 2 + 12 * (len(entries) + (ARTIST not in entries)) + 4
    if len(value) <= 4:
        field = value.ljust(4, b"\0")
        tail = b""
    else:
        field = struct.pack(order + "I", value_at)
        tail = value + b"\0" * (len(value) & 1)
    entries[ARTIST] = struct.pack(order + "HHI", ARTIST, ASCII, len(value)) + field
    block = struct.pack(order + "H", len(entries)) + b"".join(entries[tag] for tag in sorted(entries))
    block += struct.pack(order + "I", next_ifd)
    grown = bytearray(tiff) + b"\0" * (start - len(tiff)) + block + tail
    struct.pack_into(order + "I", grown, 4, directory)
    return bytes(grown)


def jpeg_segments(data):
    """(marker, start, length) of each marker segment before SOS; length counts the two length bytes."""
    if data[:2] != b"\xff\xd8":
        raise Refusal("not a JPEG")
    segments = []
    at = 2
    while at + 4 <= len(data):
        if data[at] != 0xFF:
            raise Refusal(f"no marker at {at}")
        marker = data[at + 1]
        if marker == 0xFF:
            at += 1
            continue
        (length,) = struct.unpack_from(">H", data, at + 2)
        segments.append((marker, at, length))
        if marker == 0xDA:
            break
        at += 2 + length
    return segments


def exif_segment(data):
    for marker, start, length in jpeg_segments(data):
        if marker == 0xE1 and data[start + 4:start + 10] == b"Exif\0\0":
            return start, length
    raise Refusal("the JPEG has no EXIF APP1")


def exif_grow(source, artist):
    start, length = exif_segment(source)
    tiff = source[start + 10:start + 2 + length]
    payload = b"Exif\0\0" + grow_tiff(tiff, artist)
    if len(payload) > APP1_MAX_DATA:
        raise Refusal(f"the grown APP1 would hold {len(payload)} bytes, over {APP1_MAX_DATA}")
    segment = b"\xff\xe1" + struct.pack(">H", len(payload) + 2) + payload
    return source[:start] + segment + source[start + 2 + length:]


# ISO BMFF ------------------------------------------------------------------------------------------------------


def boxes(data, start, end):
    """(type, start, header, size, size_field_width) of each box in data[start:end]."""
    found = []
    at = start
    while at + 8 <= end:
        size, kind = struct.unpack_from(">I4s", data, at)
        header, width = 8, 4
        if size == 1:
            (size,) = struct.unpack_from(">Q", data, at + 8)
            header, width = 16, 8
        elif size == 0:
            size, width = end - at, 0
        if size < header or at + size > end:
            raise Refusal(f"box {kind!r} at {at} has size {size}")
        found.append((kind.decode("latin-1"), at, header, size, width))
        at += size
    return found


def child(data, parent, kind, full=False):
    _, start, header, size, _ = parent
    body = start + header + (4 if full else 0)
    for box in boxes(data, body, start + size):
        if box[0] == kind:
            return box
    return None


def read_uint(data, at, width):
    return int.from_bytes(data[at:at + width], "big") if width else 0


def parse_iloc(data, iloc):
    """The items of an iloc box, each {id, method, base: (at, width, value), extents: [(offset, length)]} with each
    field as (position, width, value)."""
    _, start, header, _, _ = iloc
    at = start + header
    version = data[at]
    at += 4
    offset_size, length_size = data[at] >> 4, data[at] & 15
    base_size, index_size = data[at + 1] >> 4, (data[at + 1] & 15) if version in (1, 2) else 0
    at += 2
    id_width = 4 if version == 2 else 2
    count = read_uint(data, at, id_width)
    at += id_width
    items = []
    for _ in range(count):
        item = {"id": read_uint(data, at, id_width), "method": 0}
        at += id_width
        if version in (1, 2):
            item["method"] = data[at + 1] & 15
            at += 2
        item["dref"] = read_uint(data, at, 2)
        at += 2
        item["base"] = (at, base_size, read_uint(data, at, base_size))
        at += base_size
        extent_count = read_uint(data, at, 2)
        at += 2
        extents = []
        for _ in range(extent_count):
            at += index_size
            offset = (at, offset_size, read_uint(data, at, offset_size))
            at += offset_size
            length = (at, length_size, read_uint(data, at, length_size))
            at += length_size
            extents.append((offset, length))
        item["extents"] = extents
        items.append(item)
    return items


def exif_item_id(data, iinf):
    _, start, header, size, _ = iinf
    version = data[start + header]
    first = start + header + 4 + (2 if version == 0 else 4)
    for kind, at, box_header, _, _ in boxes(data, first, start + size):
        if kind != "infe":
            continue
        infe_version = data[at + box_header]
        body = at + box_header + 4
        id_width = 4 if infe_version >= 3 else 2
        if infe_version >= 2 and data[body + id_width + 2:body + id_width + 6] == b"Exif":
            return read_uint(data, body, id_width)
    raise Refusal("the file has no Exif item")


def chunk_offsets(data, start, end):
    """(position, width) of every stco and co64 entry under moov."""
    fields = []
    for kind, at, header, size, _ in boxes(data, start, end):
        if kind in ("moov", "trak", "mdia", "minf", "stbl"):
            fields += chunk_offsets(data, at + header, at + size)
        elif kind in ("stco", "co64"):
            width = 4 if kind == "stco" else 8
            (count,) = struct.unpack_from(">I", data, at + header + 4)
            fields += [(at + header + 8 + width * i, width) for i in range(count)]
    return fields


def write_uint(data, field, value, what):
    at, width, _ = field
    if value < 0 or (width == 0 and value != 0) or (width and value >= 1 << (8 * width)):
        raise Refusal(f"{what} {value} needs a wider field than its {width} bytes")
    if width:
        data[at:at + width] = value.to_bytes(width, "big")


def heif_shift(source, grow, artist):
    if grow < 8:
        raise Refusal("--grow must be at least 8, a free box's header")
    top = boxes(source, 0, len(source))
    meta = next((box for box in top if box[0] == "meta"), None)
    if meta is None:
        raise Refusal("no top-level meta box")
    _, meta_start, _, meta_size, meta_width = meta
    meta_end = meta_start + meta_size
    iloc, iinf = child(source, meta, "iloc", True), child(source, meta, "iinf", True)
    if iloc is None or iinf is None:
        raise Refusal("meta has no iloc or no iinf")
    exif_id = exif_item_id(source, iinf)
    data = bytearray(source)

    def shift(field, what):
        if field[2] >= meta_end:
            write_uint(data, field, field[2] + grow, what)

    exif = None
    for item in parse_iloc(source, iloc):
        if item["id"] == exif_id:
            exif = item
        if item["method"] != 0 or item["dref"] != 0:
            continue
        base = item["base"]
        if base[2]:
            shift(base, f"item {item['id']}'s base offset")
        else:
            for offset, _ in item["extents"]:
                shift(offset, f"item {item['id']}'s extent offset")
    if exif is None:
        raise Refusal(f"iloc does not locate the Exif item {exif_id}")
    if exif["method"] != 0 or exif["dref"] != 0 or len(exif["extents"]) != 1:
        raise Refusal("the Exif item is not one extent in this file")
    (offset, length), base = exif["extents"][0], exif["base"]
    old_at = base[2] + offset[2]
    payload = source[old_at:old_at + length[2]]
    if len(payload) < 4 or length[1] == 0:
        raise Refusal("the Exif item has no sized payload")
    tiff_at = 4 + struct.unpack_from(">I", payload)[0]
    new_payload = payload[:tiff_at] + grow_tiff(payload[tiff_at:], artist)

    for position, width in chunk_offsets(source, 0, len(source)):
        shift((position, width, read_uint(source, position, width)), "a chunk offset")
    for kind, at, _, size, width in top:
        if width == 0 and at != meta_start:
            write_uint(data, (at, 4, 0), size, f"the size of the {kind} that ran to the end")
    write_uint(data, (meta_start + (8 if meta_width == 8 else 0), meta_width or 4, meta_size), meta_size + grow,
               "meta's size")

    new_at = len(source) + grow + 8
    write_uint(data, base, 0, "the Exif item's base offset")
    write_uint(data, offset, new_at, "the Exif item's extent offset")
    write_uint(data, length, len(new_payload), "the Exif item's extent length")
    free = struct.pack(">I4s", grow, b"free") + bytes(grow - 8)
    mdat = struct.pack(">I4s", len(new_payload) + 8, b"mdat") + new_payload
    return bytes(data[:meta_end]) + free + bytes(data[meta_end:]) + mdat


# JPEG XL -------------------------------------------------------------------------------------------------------


def splice_settings():
    return metadata_pins()["jxlSplice"]


def run_tool(command, what):
    result = subprocess.run(command, capture_output=True, timeout=TOOL_TIMEOUT_SECONDS)
    if result.returncode != 0:
        raise Refusal(f"{what} failed: {result.stderr.decode(errors='replace').strip()}")
    return result


def read_pam(path):
    """(header fields, samples) of a PAM file."""
    with open(path, "rb") as f:
        data = f.read()
    end = data.index(b"ENDHDR\n") + len(b"ENDHDR\n")
    fields = dict(line.split(" ", 1) for line in data[:end].decode("ascii").splitlines()[1:-1])
    return fields, data[end:]


def decode(path, work, label):
    """(samples, icc) of a JPEG XL file through the pinned djxl, or None when it does not decode."""
    tools = metadata_tools("libjxl")
    pam, icc = os.path.join(work, label + ".pam"), os.path.join(work, label + ".icc")
    for stale in (pam, icc):
        if os.path.exists(stale):
            os.remove(stale)
    result = subprocess.run([*tools["djxl"], path, pam, "--icc_out=" + icc], capture_output=True,
                            timeout=TOOL_TIMEOUT_SECONDS)
    if result.returncode != 0 or not os.path.isfile(pam):
        return None
    fields, samples = read_pam(pam)
    profile = b""
    if os.path.isfile(icc):
        with open(icc, "rb") as f:
            profile = f.read()
    return fields, samples, profile


def encode(samples, fields, profile, work, label):
    """A lossless bare codestream of the PAM samples under the ICC profile, with the pinned jxlSplice settings."""
    tools = metadata_tools("libjxl")
    pam, icc, out = (os.path.join(work, label + suffix) for suffix in (".in.pam", ".in.icc", ".jxl"))
    header = "P7\n" + "".join(f"{key} {fields[key]}\n" for key in ("WIDTH", "HEIGHT", "DEPTH", "MAXVAL", "TUPLTYPE"))
    with open(pam, "wb") as f:
        f.write(header.encode("ascii") + b"ENDHDR\n" + samples)
    with open(icc, "wb") as f:
        f.write(profile)
    run_tool([*tools["cjxl"], pam, out, *splice_settings()["cjxl"], "-x", "icc_pathname=" + icc], "cjxl")
    with open(out, "rb") as f:
        return f.read()


def codestream(path):
    with open(path, "rb") as f:
        data = f.read()
    if data[:2] != b"\xff\x0a":
        raise Refusal(f"{path} is not a bare JPEG XL codestream")
    return data


def common_prefix(a, b):
    n = 0
    limit = min(len(a), len(b))
    while n < limit and a[n] == b[n]:
        n += 1
    return n


def common_suffix(a, b):
    n = 0
    limit = min(len(a), len(b))
    while n < limit and a[-1 - n] == b[-1 - n]:
        n += 1
    return n


def bounds(file, twin, sibling):
    """(lower, upper) of file's first-frame offset: its frames are a suffix it shares with twin, its headers a prefix
    it shares with sibling."""
    return len(file) - common_suffix(file, twin), common_prefix(file, sibling)


def first_decoding(candidates, splice, expected, work):
    """The first candidate whose splice decodes to the expected (samples, icc)."""
    path = os.path.join(work, "splice.jxl")
    for candidate in candidates:
        with open(path, "wb") as f:
            f.write(splice(candidate))
        decoded = decode(path, work, "splice")
        if decoded is not None and (decoded[1], decoded[2]) == expected:
            return candidate
    return None


def jxl_offset(file_path, twin_path, sibling_path, log=sys.stderr):
    """FILE's first-frame offset: the first offset in [lower, upper] at which TWIN's headers before SIBLING's frames
    decode to SIBLING's samples under TWIN's profile."""
    file, twin, sibling = codestream(file_path), codestream(twin_path), codestream(sibling_path)
    lower, upper = bounds(file, twin, sibling)
    shift = len(twin) - len(file)
    with tempfile.TemporaryDirectory(prefix="metadata-spike-") as work:
        twin_decoded = decode(twin_path, work, "twin")
        sibling_decoded = decode(sibling_path, work, "sibling")
        if twin_decoded is None or sibling_decoded is None:
            raise Refusal("djxl cannot decode the twin or the sibling")
        expected = (sibling_decoded[1], twin_decoded[2])
        chosen = first_decoding(range(lower, upper + 1), lambda f: twin[:f + shift] + sibling[f:], expected, work)
    print(f"jxl-offset {os.path.basename(file_path)}: bounds {lower}..{upper}, chosen {chosen}", file=log)
    if chosen is None:
        raise Refusal(f"no offset in {lower}..{upper} decodes")
    return chosen


def jxl_splice(header_path, frames_path, log=sys.stderr):
    """HEADER_SRC's headers and ICC before FRAMES_SRC's frames, the offsets bounded by re-encoded twins and siblings."""
    header, frames = codestream(header_path), codestream(frames_path)
    with tempfile.TemporaryDirectory(prefix="metadata-spike-") as work:
        header_decoded = decode(header_path, work, "header")
        frames_decoded = decode(frames_path, work, "frames")
        if header_decoded is None or frames_decoded is None:
            raise Refusal("djxl cannot decode an input")
        if header_decoded[0] != frames_decoded[0]:
            raise Refusal("the inputs differ in size or channels")
        if header_decoded[2] == frames_decoded[2] or header_decoded[1] == frames_decoded[1]:
            raise Refusal("the inputs must differ in both samples and profile")
        fields = header_decoded[0]
        # header_twin: header's samples, frames' profile; header_sibling: frames' samples, header's profile.
        header_twin = encode(header_decoded[1], fields, frames_decoded[2], work, "header-twin")
        header_sibling = encode(frames_decoded[1], fields, header_decoded[2], work, "header-sibling")
        header_bounds = bounds(header, header_twin, header_sibling)
        frames_bounds = bounds(frames, header_sibling, header_twin)
        pairs = [(h, f) for h in range(header_bounds[0], header_bounds[1] + 1)
                 for f in range(frames_bounds[0], frames_bounds[1] + 1)]
        expected = (frames_decoded[1], header_decoded[2])
        chosen = first_decoding(pairs, lambda pair: header[:pair[0]] + frames[pair[1]:], expected, work)
    print(f"jxl-splice: header bounds {header_bounds[0]}..{header_bounds[1]}, frames bounds "
          f"{frames_bounds[0]}..{frames_bounds[1]}, chosen {chosen}", file=log)
    if chosen is None:
        raise Refusal("no offset pair decodes to the frames' samples under the header's profile")
    return header[:chosen[0]] + frames[chosen[1]:]


# Command line --------------------------------------------------------------------------------------------------


def write(path, data):
    with open(path, "wb") as f:
        f.write(data)


def main(argv):
    parser = argparse.ArgumentParser(prog="metadata_spike.py")
    commands = parser.add_subparsers(dest="command", required=True)
    grow = commands.add_parser("exif-grow")
    grow.add_argument("source")
    grow.add_argument("output")
    grow.add_argument("--artist", required=True)
    heif = commands.add_parser("heif-shift")
    heif.add_argument("source")
    heif.add_argument("output")
    heif.add_argument("--grow", type=int, required=True)
    heif.add_argument("--artist", required=True)
    splice = commands.add_parser("jxl-splice")
    splice.add_argument("--offset", action="store_true")
    splice.add_argument("paths", nargs=3)
    try:
        args = parser.parse_args(argv)
    except SystemExit as stop:
        return stop.code if isinstance(stop.code, int) else 2
    try:
        if args.command == "exif-grow":
            with open(args.source, "rb") as f:
                write(args.output, exif_grow(f.read(), args.artist))
        elif args.command == "heif-shift":
            with open(args.source, "rb") as f:
                write(args.output, heif_shift(f.read(), args.grow, args.artist))
        elif args.offset:
            print(jxl_offset(*args.paths))
        else:
            header_path, frames_path, output = args.paths
            write(output, jxl_splice(header_path, frames_path))
    except (Refusal, GenerateError, OSError, struct.error, UnicodeEncodeError, subprocess.TimeoutExpired) as error:
        print(f"metadata_spike.py {args.command}: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
