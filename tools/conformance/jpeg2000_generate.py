#!/usr/bin/env python3
"""Writes the JPEG 2000 corpora from seeded pictures and the tools of jpeg2000_build.py.

    python3 tools/conformance/jpeg2000_generate.py --out <dir> [--rows <rows.json>] [--marks <marks.json>]
    python3 tools/conformance/jpeg2000_generate.py --encode --out <dir>
    python3 tools/conformance/jpeg2000_generate.py --t803 <openjpeg-data input/conformance dir> [--baseline <dir>]
                                                   [--htj2k <dir>] --out <dir>

The first form writes the commit corpus: cases/, references/ and components.json, and either the complete
manifest.json (keeping the pending marks of the committed one) or, for generate.py, its rows. A decode row's reference
is what jpeg2000_reference deliver maps the picture to. components.json holds, for every case and for the reduced,
windowed and stored-component decodes, OpenJPEG's component headers and the SHA-256 of each component's samples as
little-endian 32-bit integers; a windowed decode of a high throughput case is cut from the whole decode, because
OpenJPEG 2.5.4 leaves out such blocks when it decodes a tile in part. Its deliveries are the reduced decodes as
jpeg2000_reference deliver maps them, a SHA-256 of the PAM's samples.

It also writes vectors.json: single code-blocks and small wavelet planes with OpenJPEG's results, for tests of those
steps alone. Numbers are little-endian 32-bit values in base64, results that are only compared a SHA-256 of them.

--encode writes encode.json: for each option set, the opj_compress arguments, the source picture and the SHA-256 and
size of the codestream or file opj_compress writes. The managed encoder is held to those bytes.

--t803 writes the same files for the ITU-T T.803 codestreams (and, with --htj2k, OpenJPEG's HTJ2K files); with --baseline it first
checks OpenJPEG's own decodes against the T.803 class 1 limits, so that equality with OpenJPEG implies them. The files
and their references are never committed: their notice allows use for JPEG 2000 conformance testing only.

A damaged case is decoded twice with differently filled heap memory; a case whose samples differ is an error."""

import argparse
import base64
import hashlib
import json
import os
import shutil
import struct
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import jpeg2000_build  # noqa: E402

REPO = os.path.dirname(os.path.dirname(HERE))
COMMITTED = os.path.join(REPO, "tests", "assets", "verification", "conformance", "jpeg2000", "manifest.json")
COMMITTED_ENCODE = os.path.join(REPO, "tests", "assets", "verification", "conformance", "jpeg2000-encode", "source.json")
TIMEOUT = 300
# Extra decodes of a case: (suffix, reference arguments).
REDUCED = [(f"reduce-{n}", ["--reduce", str(n)]) for n in (1, 2)]
T803_CLASS1 = {
    # name: (reduce, peak per component, mean squared error per component), ITU-T T.803 tables C.6 and C.7
    "p0_01": (0, [0], [0]), "p0_02": (0, [0], [0]), "p0_03": (0, [0], [0]),
    "p0_04": (0, [5, 4, 6], [0.776, 0.626, 1.070]), "p0_05": (0, [2, 2, 2, 0], [0.302, 0.307, 0.269, 0]),
    "p0_06": (0, [635, 403, 378, 0], [11287, 6124, 3968, 0]), "p0_07": (0, [0, 0, 0], [0, 0, 0]),
    "p0_08": (1, [0, 0, 0], [0, 0, 0]), "p0_09": (0, [0], [0]), "p0_10": (0, [0, 0, 0], [0, 0, 0]),
    "p0_11": (0, [0], [0]), "p0_12": (0, [0], [0]), "p0_13": (0, [0, 0, 0, 0], [0, 0, 0, 0]),
    "p0_14": (0, [0, 0, 0], [0, 0, 0]), "p0_15": (0, [0], [0]), "p0_16": (0, [0], [0]),
    "p1_01": (0, [0], [0]), "p1_02": (0, [5, 4, 6], [0.765, 0.616, 1.051]),
    "p1_03": (0, [2, 2, 1, 0], [0.3, 0.210, 0.200, 0]), "p1_04": (0, [624], [3080]),
    "p1_05": (0, [40, 40, 40], [8.458, 9.816, 10.154]), "p1_06": (0, [2, 2, 2], [0.6, 0.6, 0.6]),
    "p1_07": (0, [0, 0], [0, 0]),
}


class GenerateError(Exception):
    pass


def run(command, **options):
    done = subprocess.run(command, capture_output=True, text=True, timeout=TIMEOUT, **options)
    if done.returncode not in (0, 2):
        raise GenerateError(f"{' '.join(command)} exited {done.returncode}: {(done.stderr or done.stdout).strip()[-600:]}")
    return done


def sha(path):
    with open(path, "rb") as f:
        return hashlib.sha256(f.read()).hexdigest()


# Pictures. sample() is a smooth field with an edge, a fine texture and seeded noise, so that every coding pass and
# both chroma planes carry information.

def noise(seed):
    state = seed * 2654435761 % 2**32 or 1
    while True:
        state ^= state << 13 & 0xFFFFFFFF
        state ^= state >> 17
        state ^= state << 5 & 0xFFFFFFFF
        yield state


def plane(w, h, bits, seed, signed=False):
    top = (1 << bits) - 1
    rnd = noise(seed)
    values = []
    for y in range(h):
        for x in range(w):
            v = (x * (seed % 5 + 2) * 3 + y * (seed % 3 + 1) * 4) % 512 / 511
            if (x - w * 0.4) ** 2 + (y - h * 0.5) ** 2 < (min(w, h) * 0.3) ** 2:
                v = 1 - v * 0.7
            if x > w * 0.75 and (x + y) % 2:
                v = v * 0.5
            v += ((next(rnd) >> 8) % 1000 / 999 - 0.5) * 0.06
            values.append(int(min(max(v, 0), 1) * top + 0.5) - (1 << bits - 1 if signed else 0))
    return values


def raw(planes, bits):
    code = "b" if bits <= 8 else "h"
    limit = 256 if bits <= 8 else 65536
    data = bytearray()
    for values in planes:
        data += struct.pack(f">{len(values)}{code.upper()}", *(v % limit for v in values))
    return bytes(data)


def ceil_div(a, b):
    return -(-a // b)


# High throughput refinement passes. No free encoder writes them, so refined() adds them to a codestream of cleanup
# passes: the picture gains low bit-planes, and the added bytes, seeded, are what the passes read for them.

class PacketBits:
    """A packet header's bits (ITU-T T.800 B.10.1): a zero bit follows every 0xFF byte."""

    def __init__(self, data=b""):
        self.data, self.at, self.left, self.out, self.held, self.room = data, 0, 0, bytearray(), 0, 8

    def read(self, count=1):
        value = 0
        for _ in range(count):
            if self.left == 0:
                self.left = 7 if self.at and self.data[self.at - 1] == 0xFF else 8
                self.at += 1
            self.left -= 1
            value = value << 1 | self.data[self.at - 1] >> self.left & 1
        return value

    def end(self):
        return self.at + (self.data[self.at - 1] == 0xFF)

    def write(self, value, count=1):
        for shift in range(count - 1, -1, -1):
            self.room -= 1
            self.held |= (value >> shift & 1) << self.room
            if self.room == 0:
                self.flush()

    def flush(self):
        self.out.append(self.held)
        self.held, self.room = 0, 7 if self.held == 0xFF else 8

    def aligned(self):
        if self.room < (7 if self.out and self.out[-1] == 0xFF else 8) or self.out and self.out[-1] == 0xFF:
            self.flush()
        return bytes(self.out)


def refinement(length, rnd):
    """Bytes for the refinement passes, with the pairs that both reading directions unstuff and no 0xFF run or end."""
    data = bytearray()
    for _ in range(length):
        pick = next(rnd) >> 8
        value = (0xFF, 0x7F)[pick & 1] if pick % 16 < 4 else pick >> 4 & 0xFF
        data.append(value & 0x7F if data and data[-1] == 0xFF else value)
    if data[-1] == 0xFF:
        data[-1] = 0x7E
    return bytes(data)


def refined(stream, passes, planes, seed, style=0, length=None):
    """The one-component codestream of ojph_compress's HT_WHOLE arguments with passes (1 or 2) refinement passes in every
    block, planes more bits a sample and the block style bits of style."""
    data, rnd = bytearray(stream), noise(seed)
    data[marker(stream, 0xFF51) + 40] += planes
    data[marker(stream, 0xFF52) + 12] |= style
    data[marker(stream, 0xFF5C) + 5] += planes << 3
    part = data.index(b"\xff\x90")
    at = data.index(b"\xff\x93", part) + 2
    size = struct.unpack_from(">I", data, part + 6)[0]
    end = part + size if size else len(data) - 2
    packets = bytearray()
    while at < end:
        header, added = PacketBits(data[at:end]), PacketBits()
        if header.read(2) != 3:
            raise GenerateError("a block without data cannot be refined")
        added.write(3, 2)
        while not header.read():
            added.write(0)
        added.write(1)
        if header.read():
            raise GenerateError("the block has refinement passes already")
        bits = 3
        while header.read():
            bits += 1
        cleanup = header.read(bits)
        at += header.end()
        extra = refinement(length or max(8, cleanup // 6), rnd)
        width = max(3, cleanup.bit_length(), len(extra).bit_length() - (passes == 2))
        added.write(*((2, 2) if passes == 1 else (12, 4)))
        for _ in range(width - 3):
            added.write(1)
        added.write(0)
        added.write(cleanup, width)
        added.write(len(extra), width + (passes == 2))
        packets += added.aligned() + data[at:at + cleanup] + extra
        at += cleanup
    head = data[:data.index(b"\xff\x93", part) + 2]
    struct.pack_into(">I", head, part + 6, len(head) - part + len(packets))
    return bytes(head + packets + data[end:])


# One packet a block: no wavelet, and precincts of one block.
HT_WHOLE = ["-reversible", "true", "-num_decomps", "0", "-block_size", "{32,32}", "-precincts", "{32,32}"]


class Bench:
    def __init__(self, bin_dir, work, out):
        self.bin, self.work, self.out = bin_dir, work, out
        self.rows, self.decodes, self.deliveries, self.ids = [], [], [], set()

    def tool(self, name):
        return os.path.join(self.bin, name)

    def compress(self, path, args, w=61, h=47, comps=3, bits=8, signed=False, sub=None, seed=1,
                 program="opj_compress", env=None):
        """A codestream or JP2 of planar pictures through opj_compress, with fewer levels where a tile is too small for
        its default of five."""
        tile = args[args.index("-t") + 1].split(",") if "-t" in args else (w, h)
        most = min(w, h, *(int(side) for side in tile)).bit_length()
        if "-n" not in args and most < 6:
            args = [*args, "-n", str(most)]
        sub = sub or [(1, 1)] * comps
        planes = [plane(ceil_div(w, dx), ceil_div(h, dy), bits, seed + c, signed) for c, (dx, dy) in enumerate(sub)]
        source = os.path.join(self.work, "in.raw")
        with open(source, "wb") as f:
            f.write(raw(planes, bits))
        grid = ":".join(f"{dx}x{dy}" for dx, dy in sub)
        shape = f"{w},{h},{comps},{bits},{'s' if signed else 'u'}@{grid}"
        run([self.tool(program), "-i", source, "-F", shape, "-C", "darkraise", "-o", path, *args], env=env)
        if not os.path.isfile(path):
            raise GenerateError(f"opj_compress wrote nothing for {shape} {args}")
        return path

    def ht(self, path, args, w=61, h=47, comps=3, bits=8, signed=False, sub=None, seed=1):
        sub = sub or [(1, 1)] * comps
        planes = [plane(ceil_div(w, dx), ceil_div(h, dy), bits, seed + c, signed) for c, (dx, dy) in enumerate(sub)]
        if ["-colour_trans", "true"] in [args[i:i + 2] for i in range(len(args))]:
            # ojph_compress transforms the colour of a PPM only.
            source = os.path.join(self.work, "in.ppm")
            mixed = [v for pixel in zip(*planes) for v in pixel]
            with open(source, "wb") as f:
                f.write(b"P6\n%d %d\n%d\n" % (w, h, (1 << bits) - 1) + raw([mixed], bits))
            run([self.tool("ojph_compress"), "-i", source, "-o", path, *args])
            return path
        source = os.path.join(self.work, "in.yuv")
        with open(source, "wb") as f:
            for values in planes:
                f.write(struct.pack(f"<{len(values)}{'B' if bits <= 8 else 'H'}", *(v % (256 if bits <= 8 else 65536) for v in values)))
        run([self.tool("ojph_compress"), "-i", source, "-o", path, "-dims", "{%d,%d}" % (w, h), "-num_comps", str(comps),
             "-signed", str(signed).lower(), "-bit_depth", str(bits), "-downsamp",
             ",".join("{%d,%d}" % pair for pair in sub), *args])
        return path

    def components(self, name, path, suffix, args, twice=False):
        samples = os.path.join(self.work, "out.i32")
        done = run([self.tool("jpeg2000_reference"), "components", path, samples, *args])
        entry = {"id": name + (f"/{suffix}" if suffix else ""), "input": name}
        for flag, value in zip(args[::1], args[1:] + [""]):
            if flag == "--reduce":
                entry["reduce"] = int(value)
            elif flag == "--area":
                entry["area"] = [int(v) for v in value.split(",")]
            elif flag == "--stored":
                entry["stored"] = True
        if done.returncode == 2:
            entry["refused"] = done.stderr.strip()
            return entry
        header = json.loads(done.stdout)
        with open(samples, "rb") as f:
            data = f.read()
        if twice:
            run([self.tool("jpeg2000_reference"), "components", path, samples, *args],
                env={**os.environ, "MALLOC_PERTURB_": "165"})
            with open(samples, "rb") as f:
                if f.read() != data:
                    raise GenerateError(f"{name}: OpenJPEG's samples of the damaged file depend on heap contents")
        if "area" in entry:
            data = self.window(name, path, args, header, data)
        at = 0
        for comp in header["components"]:
            size = comp["w"] * comp["h"] * 4
            comp["sha256"] = hashlib.sha256(data[at:at + size]).hexdigest()
            at += size
        entry["image"] = header["area"]
        entry["components"] = header["components"]
        entry["damaged"] = header["warnings"] + header["errors"] > 0
        return entry

    def window(self, name, path, args, header, data):
        """The windowed decode cut from the whole one, which an MQ-coded file's own windowed decode must equal."""
        whole = [arg for i, arg in enumerate(args) if arg != "--area" and (i == 0 or args[i - 1] != "--area")]
        samples = os.path.join(self.work, "whole.i32")
        full = json.loads(run([self.tool("jpeg2000_reference"), "components", path, samples, *whole]).stdout)
        planes, cut, at = read(samples), bytearray(), 0
        for part, comp in zip(header["components"], full["components"]):
            left, top = part["x0"] - comp["x0"], part["y0"] - comp["y0"]
            if "--reduce" in args:
                scale = 1 << int(args[args.index("--reduce") + 1])
                left, top = (ceil_div(part[k], scale) - ceil_div(comp[k], scale) for k in ("x0", "y0"))
            for y in range(top, top + part["h"]):
                start = at + 4 * (y * comp["w"] + left)
                cut += planes[start:start + 4 * part["w"]]
            at += 4 * comp["w"] * comp["h"]
        if bytes(cut) != data and not path.endswith(".j2c"):
            raise GenerateError(f"{name}: OpenJPEG's windowed decode is not its whole decode, cropped")
        return bytes(cut)

    def delivery(self, name, path, suffix, args):
        """A reduced decode as deliver maps it: the size, the pixel format and the SHA-256 of the PAM's samples."""
        reference = os.path.join(self.work, "out.pam")
        done = run([self.tool("jpeg2000_reference"), "deliver", path, reference, *args])
        if done.returncode:
            raise GenerateError(f"{name}/{suffix}: {done.stderr.strip()}")
        head, _, body = read(reference).partition(b"ENDHDR\n")
        fields = dict(line.split(" ", 1) for line in head.decode("ascii").splitlines()[1:])
        self.deliveries.append({"id": f"{name}/{suffix}", "input": name, "reduce": int(args[1]),
                                "width": int(fields["WIDTH"]), "height": int(fields["HEIGHT"]),
                                "pixelFormat": done.stdout.split()[0], "sha256": hashlib.sha256(body).hexdigest()})

    def case(self, name, groups, make, decodes=(), warnings=None, refuse=None, twice=False, suffix="j2k",
             channels=None):
        if name in self.ids:
            raise GenerateError(f"two cases are named {name}")
        self.ids.add(name)
        path = os.path.join(self.out, "cases", f"{name}.{suffix}")
        made = make(path)
        if isinstance(made, (bytes, bytearray)):
            with open(path, "wb") as f:
                f.write(made)
        row = {"id": name, "input": f"cases/{name}.{suffix}", "sha256": sha(path)}
        reference = os.path.join(self.out, "references", f"{name}.pam")
        done = run([self.tool("jpeg2000_reference"), "deliver", path, reference,
                    *(["--channels", channels] if channels else [])])
        if refuse:
            if os.path.exists(reference):
                os.remove(reference)
            row |= {"outcome": "refuse", "exception": refuse,
                    "referenceMessage": done.stderr.strip() or "OpenJPEG decodes it"}
        else:
            if done.returncode:
                raise GenerateError(f"{name}: OpenJPEG refuses it: {done.stderr.strip()}")
            pixel_format, warned, failed = done.stdout.split()
            if int(warned) + int(failed) and warnings is None:
                raise GenerateError(f"{name}: OpenJPEG reports {warned} warnings and {failed} errors")
            row |= {"outcome": "decode", "reference": f"references/{name}.pam", "referenceSha256": sha(reference),
                    "pixelFormat": pixel_format, "warnings": warnings or []}
            # OpenJPEG moves the components a cdef box reorders; components.json has them as stored.
            for suffix_, args in (("", ["--stored"] if channels else []), *decodes):
                self.decodes.append(self.components(name, path, suffix_, args, twice))
                if args[:1] == ["--reduce"] and "--area" not in args:
                    self.delivery(name, path, suffix_, args)
        row["groups"] = sorted(groups)
        self.rows.append(row)


# JP2 boxes and marker edits, for what opj_compress does not write.

def box(kind, payload):
    return struct.pack(">I", len(payload) + 8) + kind + payload


def colr(enum):
    return box(b"colr", struct.pack(">BBBI", 1, 0, 0, enum))


def colr_icc(profile):
    return box(b"colr", struct.pack(">BBB", 2, 0, 0) + profile)


def cdef(entries):
    return box(b"cdef", struct.pack(">H", len(entries)) + b"".join(struct.pack(">HHH", *e) for e in entries))


def jp2(stream, w, h, comps, bpc, header, after=b""):
    ihdr = box(b"ihdr", struct.pack(">IIHBBBB", h, w, comps, bpc, 7, 0, 0))
    return (box(b"jP  ", b"\r\n\x87\n") + box(b"ftyp", b"jp2 \0\0\0\0jp2 ") + box(b"jp2h", ihdr + header) + after
            + box(b"jp2c", stream))


def icc(space):
    """A minimal ICC v2 header of the colour space with an empty tag table; enough to be carried, not to convert."""
    body = bytearray(132)
    struct.pack_into(">I4sI4s4s4s", body, 0, 132, b"none", 0x02400000, b"mntr" if space != b"CMYK" else b"prtr", space,
                     b"XYZ " if space != b"CMYK" else b"Lab ")
    body[36:40] = b"acsp"
    return bytes(body)


def read(path):
    with open(path, "rb") as f:
        return f.read()


def marker(stream, code):
    """The offset of the first marker segment of the code in the main header."""
    at = 2
    while at + 4 <= len(stream):
        found, length = struct.unpack_from(">HH", stream, at)
        if found == code:
            return at
        if found == 0xFF90:
            break
        at += 2 + length
    raise GenerateError(f"no marker {code:04X} in the main header")


def commit_cases(bench):
    j2k = bench.compress

    def encoded(name, groups, args, decodes=(), suffix="j2k", warnings=None, **shape):
        bench.case(name, groups, lambda path: j2k(path, args, **shape), decodes, suffix=suffix, warnings=warnings)

    def edited(name, groups, args, edit, decodes=(), warnings=None, refuse=None, twice=False, suffix="j2k",
               channels=None, **shape):
        def make(path):
            return edit(read(j2k(os.path.join(bench.work, "base.j2k"), args, **shape)))
        bench.case(name, groups, make, decodes, warnings, refuse, twice, suffix, channels)

    # Depth, sign and component count, lossless and lossy.
    # opj_compress refuses a raw picture whose width, height, count and depth share a set bit, hence the even width.
    for bits in range(1, 17):
        encoded(f"gray-{bits}", ["depth", "reversible"], [], w=62, comps=1, bits=bits, seed=bits)
    for bits in (8, 12, 16):
        encoded(f"rgb-{bits}", ["depth", "reversible", "rct"], [], REDUCED, bits=bits, seed=20 + bits)
        encoded(f"rgb-{bits}-lossy", ["depth", "irreversible", "ict"], ["-I", "-r", "12"], REDUCED, bits=bits, seed=20 + bits)
        encoded(f"gray-{bits}-lossy", ["depth", "irreversible"], ["-I", "-r", "8"], REDUCED, comps=1, bits=bits, seed=40 + bits)
        encoded(f"gray-{bits}-signed", ["signed", "reversible"], [], comps=1, bits=bits, signed=True, seed=50 + bits)
        encoded(f"rgb-{bits}-signed-lossy", ["signed", "irreversible"], ["-I", "-r", "10"], bits=bits, signed=True, seed=60 + bits)
    encoded("rgb-8-no-mct", ["reversible"], ["-mct", "0"], seed=70)
    encoded("rgb-8-lossy-no-mct", ["irreversible"], ["-I", "-mct", "0", "-r", "10"], seed=70)
    encoded("components-2", ["components"], [], comps=2, seed=71)
    encoded("components-4", ["components"], [], comps=4, seed=72)
    encoded("components-5-lossy", ["components", "irreversible"], ["-I", "-r", "9"], comps=5, seed=73)

    # Wavelet levels and sizes down to one sample. opj_compress refuses more levels than the smaller side halves;
    # the ht-size cases carry such streams.
    for levels in (1, 2, 4, 6):
        encoded(f"resolutions-{levels}", ["levels"], ["-n", str(levels)], comps=1, seed=80 + levels,
                decodes=REDUCED if levels > 2 else [])
        encoded(f"resolutions-{levels}-lossy", ["levels", "irreversible"], ["-I", "-n", str(levels), "-r", "6"], comps=1,
                seed=80 + levels)
    for w, h in ((1, 1), (1, 19), (23, 1), (2, 2), (3, 5), (5, 3), (17, 16)):
        for kind, args in (("", []), ("-lossy", ["-I"])):
            encoded(f"size-{w}x{h}{kind}", ["small"], ["-n", str(min(w, h).bit_length()), *args], w=w, h=h, comps=1, seed=w * 7 + h)

    # Tiles, origins and progressions.
    area = [("area", ["--area", "20,15,90,60"]), ("area-reduce-1", ["--reduce", "1", "--area", "20,15,90,60"])]
    for order in ("LRCP", "RLCP", "RPCL", "PCRL", "CPRL"):
        encoded(f"order-{order.lower()}", ["progression", "tiles", "layers", "precincts"],
                ["-p", order, "-t", "48,40", "-r", "20,8,1", "-c", "[32,32],[16,16]", "-n", "4"], area, w=101, h=75, seed=90)
        encoded(f"order-{order.lower()}-subsampled", ["progression", "subsampling"],
                ["-p", order, "-r", "10,1", "-c", "[32,32],[32,32]", "-n", "3"], REDUCED, w=70, h=52,
                sub=[(1, 1), (2, 2), (2, 1)], seed=91)
    encoded("tiles-lossy", ["tiles", "irreversible"], ["-I", "-t", "33,29", "-r", "10"], area + REDUCED, w=101, h=75, seed=92)
    encoded("tiles-offset", ["tiles", "origin"], ["-d", "13,7", "-T", "5,3", "-t", "31,37", "-n", "3"],
            [("area", ["--area", "20,15,60,40"]), *REDUCED], w=77, h=59, seed=93)
    encoded("tiles-offset-lossy", ["tiles", "origin", "irreversible"],
            ["-I", "-d", "13,7", "-T", "5,3", "-t", "31,37", "-n", "3", "-r", "8"], REDUCED, w=77, h=59, seed=93)
    encoded("tiles-offset-subsampled", ["tiles", "origin", "subsampling"],
            ["-d", "11,9", "-T", "4,4", "-t", "32,32", "-n", "3", "-mct", "0"], REDUCED, w=77, h=59,
            sub=[(1, 1), (2, 2), (2, 2)], seed=94)
    encoded("tiles-tiny", ["tiles"], ["-t", "7,5", "-n", "2"], w=40, h=33, comps=1, seed=95)
    encoded("progression-change", ["progression", "poc"],
            ["-n", "4", "-POC", "T1=0,0,1,2,3,RLCP/T1=2,0,1,4,3,CPRL", "-t", "128,128"], w=64, h=64, seed=96)
    for split in "RLC":
        encoded(f"tile-parts-{split.lower()}", ["tile-parts"],
                ["-TP", split, "-t", "64,48", "-r", "15,5,1", "-p", {"R": "RLCP", "L": "LRCP", "C": "CPRL"}[split]],
                w=101, h=75, seed=97)

    # Code blocks, precincts, coding styles and markers.
    for cbw, cbh in ((4, 4), (64, 16), (4, 256), (32, 32)):
        encoded(f"block-{cbw}x{cbh}", ["code-blocks"], ["-b", f"{cbw},{cbh}"], comps=1, w=90, h=70, seed=100 + cbw)
    for mode in (1, 2, 4, 8, 16, 32, 5, 12, 63):
        encoded(f"style-{mode}", ["code-block-style"], ["-M", str(mode), "-r", "4,1"], comps=1, bits=12, w=80, h=70, seed=110)
        encoded(f"style-{mode}-lossy", ["code-block-style", "irreversible"], ["-I", "-M", str(mode), "-r", "9,3"], comps=1,
                w=80, h=70, seed=111)
    encoded("precincts-small", ["precincts"], ["-c", "[16,16],[8,8],[4,4]", "-n", "4", "-b", "8,8"], w=80, h=70, seed=120)
    encoded("markers-sop-eph", ["markers"], ["-SOP", "-EPH", "-r", "10,1"], seed=121)
    encoded("markers-plt-tlm", ["markers"], ["-PLT", "-TLM", "-t", "40,40"], w=90, h=70, seed=122)
    encoded("guard-bits-0", ["quantization"], ["-I", "-GuardBits", "1", "-r", "5"], comps=1, seed=123)
    encoded("roi", ["roi"], ["-ROI", "c=0,U=7"], seed=124)
    encoded("roi-lossy", ["roi", "irreversible"], ["-I", "-ROI", "c=1,U=12", "-r", "9"], seed=125)
    encoded("layers-psnr", ["layers"], ["-q", "28,35,45"], seed=126)
    encoded("rate-tiny", ["layers"], ["-I", "-r", "150"], w=120, h=90, seed=127)

    # Subsampling: YCbCr by layout in a codestream, and every component coarser than the grid.
    for name, sub in (("420", [(1, 1), (2, 2), (2, 2)]), ("422", [(1, 1), (2, 1), (2, 1)]), ("440", [(1, 1), (1, 2), (1, 2)])):
        encoded(f"ycc-{name}", ["subsampling", "sycc"], ["-mct", "0"], REDUCED, sub=sub, w=63, h=49, seed=130)
    encoded("ycc-420-10", ["subsampling", "sycc"], ["-mct", "0", "-I", "-r", "6"], sub=[(1, 1), (2, 2), (2, 2)], bits=10,
            w=63, h=49, seed=131)
    # A tile whose first row needs the chroma row above it: at row 29, and at row 36 halved twice.
    encoded("ycc-420-tiles", ["subsampling", "sycc", "tiles"], ["-mct", "0", "-t", "33,29"], REDUCED,
            sub=[(1, 1), (2, 2), (2, 2)], w=81, h=75, seed=134)
    encoded("ycc-420-tiles-36", ["subsampling", "sycc", "tiles"], ["-mct", "0", "-t", "44,36", "-n", "4"], REDUCED,
            sub=[(1, 1), (2, 2), (2, 2)], w=81, h=75, seed=135)
    encoded("grid-3x2", ["subsampling"], [], sub=[(3, 2)] * 3, w=120, h=80, seed=132)
    encoded("grid-mixed", ["subsampling"], ["-mct", "0"], sub=[(2, 2), (3, 1), (1, 4), (1, 1)], comps=4, w=60, h=48, seed=133)

    # Marker edits: declared depths that differ per component, and refusals.
    def depths(values):
        def edit(stream):
            data = bytearray(stream)
            at = marker(stream, 0xFF51)
            for c, value in enumerate(values):
                data[at + 40 + 3 * c] = value
            return bytes(data)
        return edit
    edited("depth-mixed", ["depth", "edited"], ["-mct", "0"], depths([7, 5, 9]), seed=140)
    edited("depth-mixed-signed", ["depth", "signed", "edited"], ["-mct", "0"], depths([7, 0x87, 0x85]), seed=141)

    def patch(code, offset, value):
        def edit(stream):
            data = bytearray(stream)
            data[marker(stream, code) + offset] = value
            return bytes(data)
        return edit
    malformed, unsupported = "MalformedFileException", "UnsupportedFormatException"
    edited("refuse-siz-zero-tile", ["refusal"], [], lambda s: s[:marker(s, 0xFF51) + 22] + bytes(4) + s[marker(s, 0xFF51) + 26:],
           refuse=malformed, seed=142)
    edited("refuse-siz-short", ["refusal"], [], patch(0xFF51, 3, 40), refuse=malformed, seed=142)
    edited("refuse-siz-no-components", ["refusal"], [], patch(0xFF51, 39, 0), refuse=malformed, seed=142)
    edited("refuse-siz-dx-zero", ["refusal"], [], patch(0xFF51, 41, 0), refuse=malformed, seed=142)
    edited("refuse-cod-transform", ["refusal"], [], patch(0xFF52, 13, 9), refuse=malformed, seed=142)
    edited("refuse-cod-levels", ["refusal"], [], patch(0xFF52, 9, 40), refuse=malformed, seed=142)
    edited("refuse-cod-block", ["refusal"], [], patch(0xFF52, 10, 12), refuse=malformed, seed=142)
    edited("refuse-header-only", ["refusal"], [], lambda s: s[:60], refuse=malformed, seed=142)
    edited("refuse-no-tile-part", ["refusal"], [], lambda s: s[:s.index(b"\xff\x90")], refuse=malformed, seed=142)

    # An MCT segment (ITU-T T.801) before the quantisation. opj_compress takes -m and writes none.
    edited("refuse-custom-mct", ["refusal"], [],
           lambda s: s[:marker(s, 0xFF5C)] + bytes.fromhex("ff740008000001010000") + s[marker(s, 0xFF5C):],
           refuse=unsupported, seed=143)

    # Truncation and damage. OpenJPEG keeps what it decoded before the damage when strict mode is off.
    for percent in (15, 35, 60, 85, 99):
        edited(f"truncated-{percent}", ["damage"], ["-p", "RLCP", "-r", "20,8,1"], lambda s, p=percent: s[:len(s) * p // 100],
               warnings=["jpeg2000.truncated"], twice=True, w=90, h=70, seed=150)
        edited(f"truncated-tiles-{percent}", ["damage", "tiles"], ["-I", "-r", "6", "-t", "48,48"],
               lambda s, p=percent: s[:len(s) * p // 100], warnings=["jpeg2000.truncated"], twice=True, w=90, h=70, seed=151)

    def flip(fraction):
        def edit(stream):
            data = bytearray(stream)
            data[int(len(data) * fraction)] ^= 0x55
            return bytes(data)
        return edit
    for index, fraction in enumerate((0.45, 0.7, 0.9)):
        edited(f"damaged-block-{index}", ["damage"], ["-SOP", "-EPH"], flip(fraction), warnings=[], twice=True, w=90, h=70, seed=152)

    # JP2: colour, channels, palettes and boxes.
    def boxed(name, groups, args, wrap, decodes=(), **shape):
        edited(name, ["jp2", *groups], args, wrap, decodes, suffix="jp2", **shape)
    encoded("jp2-gray", ["jp2"], [], comps=1, suffix="jp2", seed=160)
    encoded("jp2-rgb", ["jp2"], [], suffix="jp2", seed=161)
    encoded("jp2-rgba-lossy", ["jp2", "alpha"], ["-I", "-r", "8"], comps=4, suffix="jp2", seed=162)
    ga = cdef([(0, 0, 1), (1, 1, 0)])
    boxed("jp2-gray-alpha", ["alpha"], [], lambda s: jp2(s, 61, 47, 2, 7, colr(17) + ga), comps=2, seed=163)
    boxed("jp2-gray-alpha-16", ["alpha"], [], lambda s: jp2(s, 61, 47, 2, 15, colr(17) + ga), comps=2, bits=16, seed=164)
    rgba = [(0, 0, 1), (1, 0, 2), (2, 0, 3)]
    boxed("jp2-rgba", ["alpha"], [], lambda s: jp2(s, 61, 47, 4, 7, colr(16) + cdef([*rgba, (3, 1, 0)])), comps=4, seed=165)
    boxed("jp2-rgba-premultiplied", ["alpha"], [], lambda s: jp2(s, 61, 47, 4, 7, colr(16) + cdef([*rgba, (3, 2, 0)])),
          comps=4, seed=166)
    boxed("jp2-rgba-alpha-first", ["alpha", "channels"], ["-mct", "0"],
          lambda s: jp2(s, 61, 47, 4, 7, colr(16) + cdef([(0, 1, 0), (1, 0, 1), (2, 0, 2), (3, 0, 3)])),
          comps=4, channels="1,2,3,a0", seed=167)
    boxed("jp2-bgr-order", ["channels"], ["-mct", "0"],
          lambda s: jp2(s, 61, 47, 3, 7, colr(16) + cdef([(0, 0, 3), (1, 0, 2), (2, 0, 1)])),
          channels="2,1,0", seed=168)
    boxed("jp2-rgb-extra-unlabelled", ["channels"], [], lambda s: jp2(s, 61, 47, 4, 7, colr(16)), comps=4, seed=169)
    boxed("jp2-sycc-420", ["sycc", "subsampling"], ["-mct", "0"], lambda s: jp2(s, 63, 49, 3, 7, colr(18)), REDUCED,
          sub=[(1, 1), (2, 2), (2, 2)], w=63, h=49, seed=170)
    boxed("jp2-sycc-444-12", ["sycc"], ["-mct", "0"], lambda s: jp2(s, 61, 47, 3, 11, colr(18)), bits=12, seed=171)
    boxed("jp2-esycc", ["esycc"], ["-mct", "0"], lambda s: jp2(s, 61, 47, 3, 7, colr(24)), seed=172)
    boxed("jp2-cmyk", ["cmyk"], ["-mct", "0"], lambda s: jp2(s, 61, 47, 4, 7, colr(12)), comps=4, seed=173)
    boxed("jp2-cmyk-16", ["cmyk"], ["-mct", "0"], lambda s: jp2(s, 61, 47, 4, 15, colr(12)), comps=4, bits=16, seed=174)
    boxed("jp2-lab", ["lab"], ["-mct", "0"], lambda s: jp2(s, 61, 47, 3, 7, colr(14)), seed=175)
    # OpenJPEG warns of a bad size for every colr box with CIELab ranges, and reads them.
    boxed("jp2-lab-12-ranges", ["lab"], ["-mct", "0"], lambda s: jp2(s, 61, 47, 3, 11, box(
        b"colr", struct.pack(">BBBI7I", 1, 0, 0, 14, 100, 0, 200, 2048, 180, 1900, 0x00443530))),
          warnings=[], bits=12, seed=176)
    boxed("jp2-icc-rgb", ["icc"], [], lambda s: jp2(s, 61, 47, 3, 7, colr_icc(icc(b"RGB "))), seed=177)
    boxed("jp2-icc-gray", ["icc"], [], lambda s: jp2(s, 61, 47, 1, 7, colr_icc(icc(b"GRAY"))), comps=1, seed=178)
    boxed("jp2-icc-cmyk", ["icc", "cmyk"], ["-mct", "0"], lambda s: jp2(s, 61, 47, 4, 7, colr_icc(icc(b"CMYK"))), comps=4,
          seed=179)

    def palette(entries, columns, bits):
        values = plane(entries, columns, bits, 9)
        pack = "B" if bits <= 8 else "H"
        body = struct.pack(">HB", entries, columns) + bytes([bits - 1]) * columns
        body += b"".join(struct.pack(f">{pack}", values[c * entries + e]) for e in range(entries) for c in range(columns))
        return box(b"pclr", body) + box(b"cmap", b"".join(struct.pack(">HBB", 0, 1, c) for c in range(columns)))
    stored = [("stored", ["--stored"])]
    boxed("jp2-palette-8", ["palette"], [], lambda s: jp2(s, 61, 47, 1, 7, colr(16) + palette(256, 3, 8)), stored + REDUCED,
          comps=1, seed=180)
    boxed("jp2-palette-4", ["palette"], [], lambda s: jp2(s, 61, 47, 1, 3, colr(16) + palette(11, 3, 8)), stored, comps=1,
          bits=4, seed=181)
    boxed("jp2-palette-rgba", ["palette", "alpha"], [], lambda s: jp2(
        s, 61, 47, 1, 7, colr(16) + palette(200, 4, 8) + cdef([*rgba, (3, 1, 0)])), stored, comps=1, seed=182)
    boxed("jp2-palette-12", ["palette"], [], lambda s: jp2(s, 61, 47, 1, 7, colr(16) + palette(256, 3, 12)), stored, comps=1,
          seed=183)

    def with_length(stream):
        data = jp2(stream, 61, 47, 1, 7, colr(17), after=box(b"xml ", b"<a/>") + box(b"uuid", bytes(range(16)) + b"x"))
        at = data.rindex(b"jp2c") - 4
        return data[:at] + struct.pack(">I", 0) + data[at + 4:]
    boxed("jp2-codestream-to-end", ["boxes"], [], with_length, comps=1, seed=184)

    def extended(stream):
        data = jp2(stream, 61, 47, 1, 7, colr(17))
        at = data.rindex(b"jp2c") - 4
        return data[:at] + struct.pack(">I4sQ", 1, b"jp2c", len(stream) + 16) + stream
    boxed("jp2-codestream-extended", ["boxes"], [], extended, comps=1, seed=185)
    edited("jp2-truncated-50", ["jp2", "boxes", "damage"], ["-p", "RLCP", "-r", "20,8,1"],
           lambda s: (lambda data: data[:len(data) // 2])(jp2(s, 61, 47, 3, 7, colr(16))), warnings=["jpeg2000.truncated"],
           twice=True, suffix="jp2", seed=187)
    boxed("jp2-trailing-bytes", ["boxes"], [], lambda s: jp2(s, 61, 47, 1, 7, colr(17)) + b"\0\1\2", comps=1, seed=188)
    boxed("refuse-jp2-no-codestream", ["refusal"], [], lambda s: jp2(s, 61, 47, 1, 7, colr(17))[:-len(s) - 8],
          refuse=malformed, comps=1, seed=186)
    boxed("refuse-jp2-no-header", ["refusal"], [], lambda s: box(b"jP  ", b"\r\n\x87\n") + box(b"ftyp", b"jp2 \0\0\0\0jp2 ")
          + box(b"jp2c", s), refuse=malformed, comps=1, seed=186)

    # High throughput block coding, written by OpenJPH.
    def high(name, args, decodes=(), **shape):
        bench.case(name, ["htj2k"], lambda path: bench.ht(path, args, **shape), decodes, suffix="j2c")
    exact = ["-reversible", "true"]
    for bits in (1, 8, 12, 16):
        high(f"ht-gray-{bits}", exact, REDUCED, comps=1, bits=bits, seed=190 + bits)
    high("ht-rgb-8", [*exact, "-colour_trans", "true"], REDUCED, seed=210)
    high("ht-rgb-12-lossy", ["-colour_trans", "true", "-qstep", "0.004"], REDUCED, bits=12, seed=211)
    high("ht-gray-lossy", ["-qstep", "0.02"], comps=1, seed=212)
    high("ht-block-4x64", [*exact, "-block_size", "{4,64}"], comps=1, w=90, h=70, seed=213)
    high("ht-block-256x16", [*exact, "-block_size", "{16,256}"], comps=1, w=290, h=30, seed=214)
    high("ht-tiles", [*exact, "-colour_trans", "true", "-tile_size", "{40,32}", "-num_decomps", "3"],
         [("area", ["--area", "20,15,60,60"])], w=90, h=70, seed=215)
    high("ht-420", [*exact, "-prog_order", "CPRL"], sub=[(1, 1), (2, 2), (2, 2)], w=62, h=48, seed=216)
    for w, h in ((1, 1), (1, 9), (9, 1), (3, 5)):
        high(f"ht-size-{w}x{h}", exact, w=w, h=h, comps=1, seed=217)
        high(f"ht-size-{w}x{h}-lossy", [], w=w, h=h, comps=1, seed=217)

    for name, bits, passes, planes, style in (("ht-refined-1", 2, 1, 2, 0), ("ht-refined-2", 3, 2, 1, 0),
                                              ("ht-refined-causal", 2, 2, 2, 8)):
        bench.case(name, ["htj2k"], lambda path, bits=bits, spec=(passes, planes, 220 + planes, style): refined(
            read(bench.ht(os.path.join(bench.work, "ht.j2c"), HT_WHOLE, comps=1, bits=bits, w=61, h=47, seed=219)), *spec),
                   suffix="j2c")

    def broken(path):
        data = read(bench.ht(os.path.join(bench.work, "ht.j2c"), exact, comps=1, w=90, h=70, seed=218))
        return data[:len(data) * 2 // 3]
    bench.case("ht-truncated", ["htj2k", "damage"], broken, warnings=["jpeg2000.truncated"], twice=True, suffix="j2c")


# Vectors of single steps.

VECTOR_CASES = ("style-1", "style-2", "style-4", "style-8", "style-16", "style-32", "style-63-lossy", "style-5-lossy", "gray-16",
                "rgb-8", "roi", "block-4x4", "block-4x256", "tiles-lossy", "tiles-tiny", "size-17x16", "size-17x16-lossy",
                "size-1x19", "size-23x1", "size-3x5-lossy", "tiles-offset", "tiles-offset-lossy", "truncated-35",
                "ht-gray-8", "ht-gray-16", "ht-rgb-12-lossy", "ht-block-4x64", "ht-block-256x16", "ht-size-3x5")
# (bits, passes, planes, style, width, height, bytes of the added segment or None): block edges of 1 to 32 columns and
# every height modulo 4. A picture of 2 bits leaves the insignificant samples significance propagation needs.
VECTOR_REFINED = ((2, 1, 1, 0, 45, 39, None), (2, 2, 1, 0, 42, 33, None), (3, 2, 2, 0, 37, 34, None),
                  (2, 1, 2, 8, 41, 37, None), (2, 2, 1, 8, 55, 38, None), (8, 2, 3, 8, 33, 35, None),
                  (2, 2, 1, 0, 60, 61, 5), (2, 1, 1, 0, 46, 60, 3))
VECTOR_ENCODES = (
    ("lossless", [], {}), ("lossy", ["-I", "-r", "6"], {}), ("style-1", ["-M", "1"], {"bits": 12, "comps": 1, "w": 62}),
    ("style-4", ["-M", "4"], {"comps": 1}), ("style-63", ["-M", "63", "-I"], {"comps": 1}), ("offset", ["-d", "3,5"], {}),
    ("small", [], {"w": 17, "h": 16, "comps": 1}), ("small-lossy", ["-I"], {"w": 17, "h": 16, "comps": 1}),
    ("row-lossy", ["-I", "-n", "1"], {"w": 24, "h": 1, "comps": 1}), ("column", ["-n", "1"], {"w": 1, "h": 18, "comps": 1}),
    ("odd-origin", ["-d", "1,1", "-n", "3"], {"w": 14, "h": 11, "comps": 1}),
    ("odd-origin-lossy", ["-I", "-d", "1,1", "-n", "3"], {"w": 14, "h": 11, "comps": 1}),
)


def vectors(bench, path):
    log = os.path.join(bench.work, "vectors.jsonl")
    environment = {**os.environ, "JPEG2000_VECTORS": log}
    kept = []

    def take(name, everything=False):
        """Of each kind and orientation the first block and the largest of at most 1,100 samples, or everything."""
        chosen, largest = {}, {}
        with open(log, encoding="ascii") as f:
            lines = f.readlines()
        for number, line in enumerate(lines):
            entry = json.loads(line)
            key = (entry["kind"], entry.get("orientation"))
            size = entry["width"] * entry["height"] if "width" in entry else 1
            if size > 1100 or not entry.get("passes", [0]):
                continue
            if everything or key not in largest:
                chosen[number] = entry
            if size > largest.get(key, (0,))[0]:
                largest[key] = (size, number, entry)
        for _, number, entry in largest.values():
            chosen[number] = entry
        for number, entry in sorted(chosen.items()):
            entry = {"id": f"{name}#{number}", **entry}
            if "input" in entry:
                entry["input"] = base64.b64encode(bytes.fromhex(entry["input"])).decode()
            if "data" in entry:
                entry["data"] = base64.b64encode(bytes.fromhex(entry["data"])).decode()
            result = bytes.fromhex(entry.pop("result"))
            entry["resultLength"], entry["resultSha256"] = len(result), hashlib.sha256(result).hexdigest()
            kept.append(entry)
        os.remove(log)

    for name in VECTOR_CASES:
        case = next(row["input"] for row in bench.rows if row["id"] == name)
        run([bench.tool("vectors_reference"), "components", os.path.join(bench.out, case), os.path.join(bench.work, "out.i32")],
            env=environment)
        take(name)
    for index, (bits, passes, planes, style, w, h, length) in enumerate(VECTOR_REFINED):
        path_ = os.path.join(bench.work, "refined.j2c")
        with open(path_, "wb") as f:
            plain = bench.ht(os.path.join(bench.work, "ht.j2c"), HT_WHOLE, w=w, h=h, comps=1, bits=bits, seed=410 + index)
            f.write(refined(read(plain), passes, planes, 430 + index, style, length))
        done = run([bench.tool("vectors_reference"), "components", path_, os.path.join(bench.work, "out.i32")], env=environment)
        if '"warnings":0,"errors":0' not in done.stdout:
            raise GenerateError(f"OpenJPEG does not take the refinement passes of vector {index}")
        take(f"ht-refined-{index}", everything=True)
    for name, args, shape in VECTOR_ENCODES:
        bench.compress(os.path.join(bench.work, "vector.j2k"), args, seed=400, program="vectors_compress", env=environment,
                       **shape)
        take(f"encode-{name}")
    lines = ",\n".join(json.dumps(entry, separators=(",", ":")) for entry in kept)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(f'{{"schemaVersion":1,"reference":"OpenJPEG 2.5.4","vectors":[\n{lines}\n]}}\n')
    return len(kept)


# Encode: the option sets, each compared byte for byte.

ENCODE_SOURCES = {
    # name: (width, height, components, bits, signed, seed)
    "gray8": (131, 97, 1, 8, False, 301), "rgb8": (131, 97, 3, 8, False, 302), "rgba8": (131, 97, 4, 8, False, 303),
    "gray16": (131, 97, 1, 16, False, 304), "rgb16": (131, 97, 3, 16, False, 305), "ga8": (131, 97, 2, 8, False, 306),
    "dot": (1, 1, 3, 8, False, 307), "column": (3, 90, 1, 8, False, 308),
}
ENCODE_OPTIONS = {
    "lossless": [], "lossy-r10": ["-I", "-r", "10"], "lossy-layers": ["-I", "-r", "40,20,10"],
    "lossy-q": ["-I", "-q", "30,38"], "reversible-r": ["-r", "20,5,1"], "tiles": ["-t", "64,48"],
    "tiles-lossy": ["-I", "-r", "15", "-t", "64,48"], "blocks-32": ["-b", "32,32"], "levels-3": ["-n", "3"],
    "no-mct": ["-mct", "0"],
}
ENCODE_WIDE = {
    "rlcp": ["-p", "RLCP", "-r", "12,1"], "rpcl": ["-p", "RPCL", "-r", "12,1", "-c", "[64,64],[32,32]"],
    "pcrl": ["-p", "PCRL", "-c", "[64,64],[32,32]"], "cprl": ["-p", "CPRL", "-c", "[64,64],[32,32]"],
    "style-1": ["-M", "1"], "style-4": ["-M", "4"], "style-63": ["-M", "63", "-r", "6,1"], "sop-eph": ["-SOP", "-EPH"],
    "plt-tlm": ["-PLT", "-TLM", "-t", "64,48"], "tile-parts": ["-TP", "R", "-p", "RLCP", "-t", "64,48"],
    "rate-tight": ["-I", "-r", "200"], "q-lossless": ["-q", "30,0"], "levels-1": ["-n", "1"],
}
# Lossy options also written as JP2: the rate budget counts the boxes before the codestream.
ENCODE_JP2 = ("lossy-r10", "lossy-layers", "tiles-lossy")


def encode_corpus(bench, out):
    os.makedirs(os.path.join(out, "sources"), exist_ok=True)
    cases, sources = [], []
    for name, (w, h, comps, bits, signed, seed) in ENCODE_SOURCES.items():
        data = raw([plane(w, h, bits, seed + c, signed) for c in range(comps)], bits)
        with open(os.path.join(out, "sources", f"{name}.raw"), "wb") as f:
            f.write(data)
        sources.append({"id": name, "file": f"sources/{name}.raw", "sha256": hashlib.sha256(data).hexdigest(),
                        "width": w, "height": h, "components": comps, "bits": bits})
        options = dict(ENCODE_OPTIONS)
        if name == "rgb8":
            options |= ENCODE_WIDE
        if name in ("dot", "column"):
            options = {key: options[key] for key in ("lossless", "lossy-r10")}
        if name in ("dot", "column"):
            options = {key: [*args, "-n", str(min(w, h).bit_length())] for key, args in options.items()}
        for key, args in options.items():
            for suffix in ("j2k", "jp2") if key == "lossless" or name == "rgb8" and key in ENCODE_JP2 else ("j2k",):
                path = os.path.join(bench.work, f"out.{suffix}")
                bench.compress(path, args, w, h, comps, bits, signed, seed=seed)
                cases.append({"id": f"{name}-{key}-{suffix}", "source": name, "container": suffix, "arguments": args,
                              "sha256": sha(path), "size": os.path.getsize(path)})
    with open(os.path.join(out, "encode.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps({"schemaVersion": 1, "format": "jpeg2000-encode", "reference": "opj_compress 2.5.4 -C darkraise",
                            "sources": sources, "cases": cases}, indent=1) + "\n")
    # The regeneration check compares the corpus file by file.
    shutil.copyfile(COMMITTED_ENCODE, os.path.join(out, "source.json"))
    print(f"{len(cases)} encode cases")


# ITU-T T.803.

def read_pgx(path):
    data = read(path)
    head, _, body = data.partition(b"\n")
    fields = head.decode("latin-1").replace("+", " + ").replace("-", " - ").split()
    w, h = int(fields[-2]), int(fields[-1])
    bits = int(fields[-3])
    signed = "-" in fields
    little = fields[1] == "LM"
    kind = ("b" if signed else "B") if bits <= 8 else ("h" if signed else "H") if bits <= 16 else ("i" if signed else "I")
    size = struct.calcsize(kind)
    return w, h, struct.unpack(f"{'<' if little else '>'}{w * h}{kind}", body[:w * h * size])


def t803(bench, folder, baseline, ht_folder, out):
    failures, checked = [], 0
    files = [(os.path.join(folder, name), name) for name in sorted(os.listdir(folder))
             if name.endswith((".j2k", ".j2c", ".jp2"))]
    if ht_folder:
        files += [(os.path.join(ht_folder, name), f"htj2k-{name}") for name in sorted(os.listdir(ht_folder))
                  if name.endswith((".j2k", ".jph", ".jhc"))]
    for name in ("cases", "references"):
        os.makedirs(os.path.join(out, name), exist_ok=True)
    for path, name in files:
        case, reference = os.path.join(out, "cases", name), os.path.join(out, "references", f"{name}.pam")
        shutil.copyfile(path, case)
        pixel_format, _, _ = run([bench.tool("jpeg2000_reference"), "deliver", case, reference]).stdout.split()
        bench.rows.append({"id": name, "input": f"cases/{name}", "sha256": sha(case), "outcome": "decode",
                           "reference": f"references/{name}.pam", "referenceSha256": sha(reference),
                           "pixelFormat": pixel_format, "groups": ["htj2k" if name.startswith("htj2k-") else "t803"]})
        for suffix, args in (("", []), *REDUCED):
            bench.decodes.append(bench.components(name, path, suffix, args))
        stem = name.rsplit(".", 1)[0]
        if not baseline or stem not in T803_CLASS1:
            continue
        reduce, peaks, errors = T803_CLASS1[stem]
        samples = os.path.join(bench.work, "t803.i32")
        header = json.loads(run([bench.tool("jpeg2000_reference"), "components", path, samples, "--reduce", str(reduce)]).stdout)
        data, at = read(samples), 0
        for c, comp in enumerate(header["components"][:len(peaks)]):
            count = comp["w"] * comp["h"]
            values = struct.unpack_from(f"<{count}i", data, at)
            at += count * 4
            w, h, expected = read_pgx(os.path.join(baseline, f"c1{stem}_{c}.pgx"))
            if (w, h) != (comp["w"], comp["h"]):
                failures.append(f"{stem} component {c}: {comp['w']}x{comp['h']} where the reference is {w}x{h}")
                continue
            differences = [abs(a - b) for a, b in zip(values, expected)]
            peak, mse = max(differences), sum(d * d for d in differences) / count
            checked += 1
            if peak > peaks[c] or mse > errors[c]:
                failures.append(f"{stem} component {c}: peak {peak} (limit {peaks[c]}), mse {mse:.3f} (limit {errors[c]})")
    if baseline:
        print(f"T.803 class 1: {checked} components checked, {len(failures)} outside")
        for failure in failures:
            print("  " + failure)
    write_decodes(bench, os.path.join(out, "components.json"))
    if failures:
        raise GenerateError("OpenJPEG does not meet the T.803 limits")


def write_decodes(bench, path):
    document = {"schemaVersion": 1, "reference": "OpenJPEG 2.5.4", "decodes": bench.decodes}
    if bench.deliveries:
        document["deliveries"] = bench.deliveries
    lines = json.dumps(document, indent=None, separators=(",", ":")).replace('{"id":', '\n{"id":')
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(lines + "\n")


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--out", required=True)
    parser.add_argument("--rows")
    parser.add_argument("--marks")
    parser.add_argument("--encode", action="store_true")
    parser.add_argument("--t803")
    parser.add_argument("--baseline")
    parser.add_argument("--htj2k")
    args = parser.parse_args(argv)
    marks = {}
    committed = COMMITTED.replace("jpeg2000", "jpeg2000-t803") if args.t803 else COMMITTED
    marks_path = args.marks or (committed if os.path.isfile(committed) else None)
    if marks_path:
        with open(marks_path, encoding="utf-8") as f:
            loaded = json.load(f)
        marks = loaded if args.marks else {case["id"]: case.get("pending") for case in loaded["cases"]}
    pins = jpeg2000_build.load_pins()
    bin_dir = os.path.join(jpeg2000_build.build(pins), "bin")
    out = os.path.abspath(args.out)
    os.makedirs(out, exist_ok=True)
    try:
        with tempfile.TemporaryDirectory(prefix="jpeg2000-") as work:
            bench = Bench(bin_dir, work, out)
            if args.encode:
                encode_corpus(bench, out)
                return 0
            if args.t803:
                t803(bench, args.t803, args.baseline, args.htj2k, out)
            else:
                for name in ("cases", "references"):
                    os.makedirs(os.path.join(out, name), exist_ok=True)
                commit_cases(bench)
                write_decodes(bench, os.path.join(out, "components.json"))
                print(f"{vectors(bench, os.path.join(out, 'vectors.json'))} vectors")
    except GenerateError as error:
        print(f"::error::{error}", file=sys.stderr)
        return 1
    for row in bench.rows:
        mark = marks.get(row["id"])
        if mark:
            row["pending"] = mark
    bench.rows.sort(key=lambda row: row["id"])
    if args.rows:
        with open(args.rows, "w", encoding="utf-8", newline="\n") as f:
            json.dump(bench.rows, f)
    else:
        corpus = "jpeg2000-t803" if args.t803 else "jpeg2000"
        compiler = run(["cc", "--version"]).stdout.splitlines()[0].strip()
        manifest = {"schemaVersion": 1, "format": corpus, "toleranceId": "conformance/jpeg2000",
                    "reference": {"library": "openjpeg", "version": pins["openjpeg"]["version"], "compiler": compiler,
                                  "os": jpeg2000_build.generate.os_name(), "canonical": "rgba16"},
                    "cases": bench.rows}
        with open(os.path.join(out, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
            f.write(json.dumps(manifest, indent=2) + "\n")
    print(f"{len(bench.rows)} cases, {len(bench.decodes)} component decodes")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
