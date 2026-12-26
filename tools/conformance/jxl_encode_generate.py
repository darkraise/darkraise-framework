"""Writes the JPEG XL encoder's corpus, tests/assets/verification/conformance/jpeg-xl-encode, with libjxl 0.11.2.

    python3 tools/conformance/jxl_encode_generate.py --out DIR   write the corpus into DIR
    python3 tools/conformance/jxl_encode_generate.py --verify    regenerate and compare with the committed corpus
    python3 tools/conformance/jxl_encode_generate.py --check DIR [--kinds lossless,jpeg,lossy] [--report FILE]
        check the files Darkraise's encoder wrote into DIR with the released djxl and ssimulacra2; exit 1 and one line
        per fault when a file is missing, does not give its source back or is over its limit
    python3 tools/conformance/jxl_encode_generate.py --inputs    print the committed files outside the corpus it reads

cases/<source> holds the inputs: binary PNM and PAM drawn by this script or cropped from a benchmark photograph, JPEGs
the pinned cjpegli makes of two of them, and the ICC profiles some cases give their picture. references/<case>.jxl is
what jxl_trace writes for the case, checked with the released djxl: a lossless case must come back exactly, a JPEG byte
for byte. references/<case>.trace.gz holds the stages of that encode, the records jxl_encode_patches/0001-trace.patch
describes; a record of type '=' has the same value as the record of that name in the case's "base". encode.json lists
the cases, under "photographs" the sizes and scores of the benchmark photographs and under "recompressed" the sizes of
conformance/jpeg's files (null: libjxl refuses the file), whose encoded files are not kept. A score is the released
ssimulacra2's for the pixels jxl_trace decodes, because the released djxl picks its vector code by the processor and
gives a lossy file other pixels on another one.

DIR holds, by kind, what the tests write into the folder DARKRAISE_JXL_ENCODE_DIR names:
    lossless    <case>.jxl per lossless case, <photograph>-d0-e<effort>.jxl per row, and per entry of the codec's
                EncodeFormats format-<name>.jxl beside its source format-<name>.pam
    jpeg        <case>.jxl per JPEG case and recompressed-<file without .jpg>.jxl per row that has a size
    lossy       <case>.jxl per lossy case and <photograph>-d<distance>-e<effort>.jxl per row
Needs Linux x86-64 with AVX2."""

import argparse
import filecmp
import gzip
import hashlib
import json
import os
import re
import struct
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, HERE)

import generate  # noqa: E402
import jxl_encode_build  # noqa: E402
from hevc_generate import read_png  # noqa: E402

ASSETS = os.path.join(REPO, "tests", "assets", "verification")
CORPUS = os.path.join(ASSETS, "conformance", "jpeg-xl-encode")
PHOTOGRAPHS = os.path.join(ASSETS, "benchmark", "png", "images")
MEASURED = ("kodim01", "kodim05", "kodim09", "kodim13", "kodim17", "kodim21")
DISTANCES = (0.5, 1, 2, 4)
SETTING_BUFFERING = 34
JPEGS = os.path.join(ASSETS, "conformance", "jpeg", "cases")
PROFILES = {
    "display-p3.icc": os.path.join(ASSETS, "conformance", "icc", "cases", "profiles", "builtin-display-p3.icc"),
    "adobe-rgb.icc": os.path.join(ASSETS, "conformance", "icc", "cases", "profiles", "builtin-adobe-rgb.icc"),
    "gray.icc": os.path.join(ASSETS, "icc", "gray.icc"),
    "srgb-table.icc": os.path.join(ASSETS, "icc", "v2-srgb.icc"),
}
FORMATS = ("gray8", "gray16", "grayalpha8", "grayalpha16", "rgb8", "rgb16", "rgba8", "rgba16", "bgra8", "bgra16")

# The limits of --check: a size against the reference's (1 is 100 %), a score as a difference to the reference's.
CASE_SIZE = {"lossless": 0.001, "jpeg": 0.005, "lossy": 0.015}
WIDE_SIZE = 0.02
LOSSLESS_TOTAL, JPEG_TOTAL = 0.002, 0.005
LOSSY_TOTAL, LOSSY_MEAN = 0.005, -0.1
LOSSY_PICTURE, LOSSY_PICTURE_SCORE = 0.015, -0.4


def lcg(seed):
    while True:
        seed = (seed * 1103515245 + 12345) & 0x7FFFFFFF
        yield seed >> 16


def pnm(width, height, channels, maxval, samples):
    code = "B" if maxval == 255 else "H"
    data = struct.pack(f">{len(samples)}{code}", *samples)
    if channels in (1, 3):
        return f"P{5 if channels == 1 else 6}\n{width} {height}\n{maxval}\n".encode() + data
    kind = {2: "GRAYSCALE_ALPHA", 4: "RGB_ALPHA"}[channels]
    return (f"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH {channels}\nMAXVAL {maxval}\nTUPLTYPE {kind}\nENDHDR\n").encode() + data


def crop(name, x, y, width, height, gray=False):
    rows = read_png(os.path.join(PHOTOGRAPHS, name + ".png"))[2]
    samples = b"".join(row[x * 3:(x + width) * 3] for row in rows[y:y + height])
    if gray:
        rgb = zip(samples[::3], samples[1::3], samples[2::3])
        return pnm(width, height, 1, 255, [(77 * r + 150 * g + 29 * b + 128) >> 8 for r, g, b in rgb])
    return pnm(width, height, 3, 255, samples)


def smooth(width, height, channels, maxval, seed, noise):
    """A slope per channel with a little noise, so every predictor and many properties are used."""
    random = lcg(seed)
    samples = []
    for y in range(height):
        for x in range(width):
            for c in range(channels):
                base = (x * (3 + c) + y * (5 - c)) * maxval // (8 * (width + height)) + c * maxval // 9
                samples.append(max(0, min(maxval, base + next(random) % (2 * noise + 1) - noise)))
    return samples


def with_alpha(width, height, seed, maxval=255):
    """Colour under alpha, with fully transparent and fully opaque areas and an edge between them."""
    colour = smooth(width, height, 3, maxval, seed, 3 * (maxval // 255))
    samples = []
    for y in range(height):
        for x in range(width):
            distance = abs(2 * x - width) + abs(2 * y - height)
            alpha = max(0, min(maxval, (width - distance) * 8 * (maxval // 255)))
            samples += colour[3 * (y * width + x):3 * (y * width + x) + 3] + [alpha]
    return pnm(width, height, 4, maxval, samples)


def rotated(jpeg):
    """A JPEG with an Exif segment before its other segments that says: turn 90 degrees clockwise."""
    tiff = b"MM\0*" + struct.pack(">IHHHIHHI", 8, 1, 0x0112, 3, 1, 6, 0, 0)
    payload = b"Exif\0\0" + tiff
    return jpeg[:2] + b"\xff\xe1" + struct.pack(">H", len(payload) + 2) + payload + jpeg[2:]


def graphic(width, height, seed):
    """Screen-like content: flat panels, one-pixel rules and glyph-sized strokes in 12 colours."""
    random = lcg(seed)
    colours = [(250, 250, 252), (32, 34, 40), (38, 110, 220), (226, 230, 238), (200, 40, 48), (22, 140, 84),
               (120, 124, 134), (255, 196, 0), (90, 60, 180), (0, 0, 0), (255, 255, 255), (180, 200, 220)]
    pixels = [colours[0]] * (width * height)

    def fill(x0, y0, x1, y1, colour):
        for y in range(max(0, y0), min(height, y1)):
            for x in range(max(0, x0), min(width, x1)):
                pixels[y * width + x] = colour

    fill(0, 0, width, 14, colours[1])
    fill(0, 14, 48, height, colours[3])
    for i in range(9):
        x, y = 56 + next(random) % (width - 100), 20 + next(random) % (height - 50)
        fill(x, y, x + 20 + next(random) % 60, y + 10 + next(random) % 24, colours[2 + next(random) % 10])
    for line in range(20, height - 8, 11):
        x = 54
        while x < width - 10:
            for _ in range(3):
                if next(random) % 2:
                    fill(x + next(random) % 5, line, x + 1 + next(random) % 5, line + 7, colours[1])
                else:
                    fill(x, line + next(random) % 7, x + 5, line + 1 + next(random) % 7, colours[1])
            x += 6 if next(random) % 6 else 12
    return pnm(width, height, 3, 255, [value for pixel in pixels for value in pixel])


def sources():
    return {
        "photo.ppm": crop("kodim05", 180, 210, 272, 72),
        "odd.ppm": crop("kodim19", 300, 100, 67, 45),
        "gray8.pgm": crop("kodim21", 260, 150, 100, 72, gray=True),
        "graphic.ppm": graphic(300, 120, 11),
        "gradient.ppm": pnm(96, 64, 3, 255, smooth(96, 64, 3, 255, 5, 1)),
        "gray16.pgm": pnm(64, 48, 1, 65535, smooth(64, 48, 1, 65535, 7, 300)),
        "rgb16.ppm": pnm(72, 40, 3, 65535, smooth(72, 40, 3, 65535, 9, 200)),
        "alpha.pam": with_alpha(80, 56, 13),
        "alpha16.pam": with_alpha(64, 40, 19, 65535),
        "tiny.ppm": pnm(1, 1, 3, 255, [200, 30, 90]),
        "row.ppm": pnm(61, 1, 3, 255, smooth(61, 1, 3, 255, 15, 4)),
        "wide.ppm": pnm(2056, 8, 3, 255, smooth(2056, 8, 3, 255, 17, 4)),
    }


def cases():
    """(id, source, distance, effort, base, settings, profile); distance None is a JPEG recompression."""
    rows = [(f"lossless-photo-e{e}", "photo.ppm", 0, e, None, ()) for e in (7, 3, 4, 5, 6)]
    rows += [(f"lossless-graphic-e{e}", "graphic.ppm", 0, e, None, ()) for e in (7, 3, 5)]
    for name in ("odd.ppm", "gray8.pgm", "gradient.ppm", "gray16.pgm", "rgb16.ppm", "alpha.pam", "alpha16.pam",
                 "tiny.ppm", "row.ppm"):
        rows.append((f"lossless-{name.split('.')[0]}-e7", name, 0, 7, None, ()))
    rows.append(("lossless-alpha-e3", "alpha.pam", 0, 3, None, ()))
    rows.append(("lossless-wide-e7", "wide.ppm", 0, 7, None, ((SETTING_BUFFERING, -1),)))
    rows += [("jpeg-photo-444-e7", "photo-444.jpg", None, 7, None, ()),
             ("jpeg-photo-444-e3", "photo-444.jpg", None, 3, None, ()),
             ("jpeg-photo-420-e7", "photo-420.jpg", None, 7, None, ()),
             ("jpeg-photo-420-progressive-e7", "photo-420-progressive.jpg", None, 7, None, ()),
             ("jpeg-gray-e7", "gray8.jpg", None, 7, None, ()),
             ("jpeg-exif-rotated-e7", "photo-444-rotated.jpg", None, 7, "jpeg-photo-444-e7", ())]
    rows.append(("lossy-photo-d1-e7", "photo.ppm", 1, 7, None, ()))
    rows += [(f"lossy-photo-d1-e{e}", "photo.ppm", 1, e, "lossy-photo-d1-e7", ()) for e in (3, 4, 5, 6)]
    rows += [(f"lossy-photo-d{d}-e7", "photo.ppm", d, 7, "lossy-photo-d1-e7", ()) for d in (0.1, 0.5, 2, 4, 8, 19)]
    for name in ("graphic.ppm", "odd.ppm", "gray8.pgm", "gradient.ppm", "gray16.pgm", "rgb16.ppm", "alpha.pam",
                 "alpha16.pam", "tiny.ppm", "row.ppm", "wide.ppm"):
        rows.append((f"lossy-{name.split('.')[0]}-d1-e7", name, 1, 7, None, ()))
    profiled = [("lossless-odd-p3-e7", "odd.ppm", 0, 7, "lossless-odd-e7", (), "display-p3.icc"),
                ("lossless-tiny-srgb-table-e7", "tiny.ppm", 0, 7, None, (), "srgb-table.icc"),
                ("lossy-odd-p3-d1-e7", "odd.ppm", 1, 7, None, (), "display-p3.icc"),
                ("lossy-odd-adobe-d1-e7", "odd.ppm", 1, 7, None, (), "adobe-rgb.icc"),
                ("lossy-gray8-profile-d1-e7", "gray8.pgm", 1, 7, None, (), "gray.icc")]
    return [(*row, None) for row in rows] + profiled


def records(path):
    """The records of a stage dump, in order: (name, header bytes, sample bytes)."""
    with open(path, "rb") as f:
        data = f.read()
    position, found = 0, []
    while position < len(data):
        length, = struct.unpack_from("<I", data, position)
        name = data[position + 4:position + 4 + length].decode()
        after = position + 4 + length
        kind, rank = chr(data[after]), data[after + 1]
        dims = struct.unpack_from(f"<{rank}I", data, after + 2)
        size = 1 if kind in "bc" else 4
        for dim in dims:
            size *= dim
        start = after + 2 + 4 * rank
        found.append((name, data[after:start], data[start:start + size]))
        position = start + size
    return found


def pack(found, base):
    known = {name: (header, samples) for name, header, samples in base or ()}
    parts = []
    for name, header, samples in found:
        text = name.encode()
        parts.append(struct.pack("<I", len(text)) + text)
        parts.append(b"=\0" if known.get(name) == (header, samples) else header + samples)
    return gzip.compress(b"".join(parts), 9, mtime=0)


def kept(found, lossless):
    """The stages the tests read. A lossless encode's XYB planes are its source's samples, which cases/ holds."""
    return [record for record in found if not (lossless and record[0].startswith("xyb/"))]


def tool(tools, name, *arguments, env=None):
    result = subprocess.run([os.path.join(tools, name), *map(str, arguments)], capture_output=True, text=True, timeout=600,
                            env={**os.environ, **(env or {})})
    if result.returncode != 0:
        raise generate.GenerateError(f"{name} {' '.join(map(str, arguments))}: {result.stderr.strip()[-400:]}")
    return result.stdout


def encode(tools, source, output, distance, effort, settings=(), trace=None, profile=None):
    arguments = [source, output, "--distance", distance or 0, "--effort", effort]
    if profile:
        arguments += ["--icc", profile]
    for setting, value in settings:
        arguments += ["--set", f"{setting}={value}"]
    tool(tools, "jxl_trace", *arguments, env={"DARKRAISE_JXL_TRACE": trace} if trace else None)


def pnm_samples(path):
    """Everything of a PNM or PAM after its header, which djxl and this script space differently."""
    with open(path, "rb") as f:
        data = f.read()
    if data[:2] == b"P7":
        return data[data.index(b"ENDHDR\n") + 7:]
    position = 0
    for _ in range(3):
        position = data.index(b"\n", position) + 1
    return data[position:]


def alpha_samples(path):
    """The alpha bytes of a PAM."""
    with open(path, "rb") as f:
        header = f.read(200).split(b"ENDHDR\n")[0].split()
    channels, size = int(header[header.index(b"DEPTH") + 1]), 1 if header[header.index(b"MAXVAL") + 1] == b"255" else 2
    samples = pnm_samples(path)
    pixel = channels * size
    return b"".join(samples[i:i + size] for i in range(pixel - size, len(samples), pixel))


def score(tools, source_png, encoded, work):
    """The score of a file, the same on every machine."""
    decoded = os.path.join(work, "decoded.ppm")
    tool(tools, "jxl_trace", "--decode", encoded, decoded)
    return round(float(tool(tools, "ssimulacra2", source_png, decoded).split()[0]), 3)


def photograph_ppm(name, work):
    path = os.path.join(work, name + ".ppm")
    if not os.path.exists(path):
        width, height, rows = read_png(os.path.join(PHOTOGRAPHS, name + ".png"))
        write(path, pnm(width, height, 3, 255, b"".join(rows)))
    return path


def photograph_rows(tools, work):
    rows = []
    for name in MEASURED:
        png = os.path.join(PHOTOGRAPHS, name + ".png")
        ppm, output = photograph_ppm(name, work), os.path.join(work, name + ".jxl")
        for effort in (3, 5, 7):
            encode(tools, ppm, output, 0, effort)
            rows.append({"image": name, "distance": 0, "effort": effort, "bytes": os.path.getsize(output)})
            for distance in DISTANCES:
                encode(tools, ppm, output, distance, effort)
                rows.append({"image": name, "distance": distance, "effort": effort, "bytes": os.path.getsize(output),
                             "ssimulacra2": score(tools, png, output, work)})
    return rows


def recompressed_rows(tools, work):
    """The size of each of conformance/jpeg's files as libjxl recompresses it, null where it refuses the file."""
    rows, output, back = [], os.path.join(work, "jpeg.jxl"), os.path.join(work, "jpeg.jpg")
    for name in sorted(os.listdir(JPEGS)):
        source, size = os.path.join(JPEGS, name), None
        try:
            encode(tools, source, output, None, 7)
        except generate.GenerateError:
            pass
        else:
            tool(tools, "djxl", output, back, "--quiet")
            if not filecmp.cmp(source, back, shallow=False):
                raise generate.GenerateError(f"{name}: djxl does not give the JPEG back")
            size = os.path.getsize(output)
        rows.append({"file": name, "bytes": size})
    return rows


def write(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(data)


def reference(pins):
    """What encode.json says of the build its references come from."""
    return {"libjxl": pins["libjxl"]["version"], "flags": pins["flags"],
            "patches": [os.path.basename(patch["file"]) for patch in pins["patches"]]}


def build(target):
    pins = jxl_encode_build.load_pins()
    tools = jxl_encode_build.ensure(pins)
    entries, bases, listed = [], {}, []
    with tempfile.TemporaryDirectory() as work:
        for name, data in sources().items():
            write(os.path.join(target, "cases", name), data)
        for name, source, options in (
                ("photo-444.jpg", "photo.ppm", ("-q", 90, "--chroma_subsampling=444", "-p", 0)),
                ("photo-420.jpg", "photo.ppm", ("-q", 85, "--chroma_subsampling=420", "-p", 0)),
                ("photo-420-progressive.jpg", "photo.ppm", ("-q", 85, "--chroma_subsampling=420", "-p", 2)),
                ("gray8.jpg", "gray8.pgm", ("-q", 90, "-p", 0))):
            tool(tools, "cjpegli", os.path.join(target, "cases", source), os.path.join(target, "cases", name), *options)
        with open(os.path.join(target, "cases", "photo-444.jpg"), "rb") as f:
            write(os.path.join(target, "cases", "photo-444-rotated.jpg"), rotated(f.read()))
        for name, path in PROFILES.items():
            with open(path, "rb") as f:
                write(os.path.join(target, "cases", name), f.read())
        for case, source, distance, effort, base, settings, profile in cases():
            path = os.path.join(target, "cases", source)
            output = os.path.join(target, "references", case + ".jxl")
            os.makedirs(os.path.dirname(output), exist_ok=True)
            trace = os.path.join(work, "trace")
            encode(tools, path, output, distance, effort, settings, trace,
                   os.path.join(target, "cases", profile) if profile else None)
            if not distance:
                back = os.path.join(work, "back" + (os.path.splitext(source)[1]))
                tool(tools, "djxl", output, back, "--quiet")
                same = filecmp.cmp(path, back, shallow=False) if distance is None else pnm_samples(path) == pnm_samples(back)
                if not same:
                    raise generate.GenerateError(f"{case}: djxl does not give the source back")
            found = kept(records(trace), not distance)
            bases[case] = found
            write(os.path.join(target, "references", case + ".trace.gz"), pack(found, bases.get(base)))
            entry = {"id": case, "source": source, "kind": "jpeg" if distance is None else "lossy" if distance else "lossless",
                     "effort": effort, "bytes": os.path.getsize(output)}
            if distance:
                entry["distance"] = distance
            if base:
                entry["base"] = base
            if profile:
                entry["profile"] = profile
            if settings:
                entry["settings"] = {str(k): v for k, v in settings}
            entries.append(entry)
        measured = photograph_rows(tools, work)
        recompressed = recompressed_rows(tools, work)
    for folder in ("cases", "references"):
        for name in sorted(os.listdir(os.path.join(target, folder))):
            path = os.path.join(target, folder, name)
            if name.endswith(".gz"):
                with gzip.open(path) as f:
                    listed.append({"file": f"{folder}/{name}", "contentSha256": hashlib.sha256(f.read()).hexdigest()})
            else:
                listed.append({"file": f"{folder}/{name}", "sha256": generate.file_sha256(path)})
    document = {"schemaVersion": 1, "reference": reference(pins),
                "files": listed, "cases": entries, "photographs": measured, "recompressed": recompressed}
    lines = json.dumps(document, indent=1)
    write(os.path.join(target, "encode.json"), (lines + "\n").encode())
    write(os.path.join(target, "source.json"), (json.dumps({
        "set": "commit", "byteCap": 10485760, "generator": "tools/conformance/jxl_encode_generate.py",
        "photographs": "tests/assets/verification/benchmark/png/images (Kodak lossless true colour suite, its source.json)",
        "profiles": "conformance/icc (its source.json) and icc/README.md, written by the project",
        "reference": "libjxl 0.11.2 built by tools/conformance/jxl_encode_build.py (BSD-3-Clause)"}, indent=2) + "\n").encode())


def verify():
    with tempfile.TemporaryDirectory() as fresh:
        build(fresh)
        with open(os.path.join(fresh, "encode.json"), encoding="utf-8") as a, \
                open(os.path.join(CORPUS, "encode.json"), encoding="utf-8") as b:
            new, old = json.load(a), json.load(b)
    for part in ("reference", "files", "cases", "photographs", "recompressed"):
        if new[part] != old[part]:
            print(f"encode.json's {part} differ from the regeneration", file=sys.stderr)
            return 1
    return 0


class Checker:
    """What --check finds in one folder: the faults, and a row per file for the report."""

    def __init__(self, tools, directory, work):
        self.tools, self.directory, self.work = tools, directory, work
        self.faults, self.rows = [], []

    def file(self, name, reference, limit):
        """The path of our file, or None with a fault; its size against the reference's when there is one."""
        path = os.path.join(self.directory, name + ".jxl")
        if not os.path.isfile(path):
            self.faults.append(f"{name}: the file is missing")
            return None
        size = os.path.getsize(path)
        self.rows.append({"name": name, "bytes": size, "reference": reference})
        if reference and limit is not None and size > reference * (1 + limit):
            self.faults.append(f"{name}: {size} bytes, the reference's {reference} by {size / reference - 1:+.3%}")
        return path

    def decoded(self, name, path, extension, *options):
        back = os.path.join(self.work, "back" + extension)
        try:
            tool(self.tools, "djxl", path, back, "--num_threads=0", "--quiet", *options)
        except generate.GenerateError as error:
            self.faults.append(f"{name}: {error}")
            return None
        return back

    def exact(self, name, path, source):
        back = self.decoded(name, path, os.path.splitext(source)[1])
        if back and pnm_samples(back) != pnm_samples(source):
            self.faults.append(f"{name}: djxl's samples are not the source's")

    def profile(self, name, path, expected):
        icc = os.path.join(self.work, "profile.icc")
        if self.decoded(name, path, ".pam", f"--orig_icc_out={icc}") and not filecmp.cmp(icc, expected, shallow=False):
            self.faults.append(f"{name}: the embedded profile is not the source's")

    def colours(self, name, path, reference):
        """A lossy file states the profile's colour space as the reference does, its numbers within 1e-4."""
        ours, theirs = (self.information(file, "Color space") for file in (path, reference))
        number = re.compile(r"\d+\.\d+")
        near = all(abs(float(a) - float(b)) <= 1e-4 for a, b in zip(number.findall(ours), number.findall(theirs)))
        if number.sub("#", ours) != number.sub("#", theirs) or not near:
            self.faults.append(f"{name}: the colour space is {ours}, not {theirs}")

    def jpeg(self, name, path, source, reference):
        back = self.decoded(name, path, ".jpg")
        if back and not filecmp.cmp(back, source, shallow=False):
            self.faults.append(f"{name}: djxl does not give the JPEG back byte for byte")
        ours, theirs = (self.information(file, "Orientation") for file in (path, reference))
        if ours != theirs:
            self.faults.append(f"{name}: orientation {ours}, not {theirs}")

    def information(self, path, label):
        lines = tool(self.tools, "jxlinfo", "-v", path).splitlines()
        return next(line.split(":", 1)[1].strip() for line in lines if line.startswith(label + ":"))

    def total(self, what, pairs, limit):
        if pairs:
            change = sum(ours for ours, _ in pairs) / sum(reference for _, reference in pairs) - 1
            print(f"{what}: {len(pairs)} files, size {change:+.3%}")
            if change > limit:
                self.faults.append(f"{what}: the total is {change:+.3%}, over {limit:+.1%}")


def check_directory(directory, kinds, report):
    tools = jxl_encode_build.ensure()
    with open(os.path.join(CORPUS, "encode.json"), encoding="utf-8") as f:
        document = json.load(f)
    with tempfile.TemporaryDirectory() as work:
        checker = Checker(tools, directory, work)
        jpegs = []
        for case in document["cases"]:
            if case["kind"] not in kinds:
                continue
            name, source = case["id"], os.path.join(CORPUS, "cases", case["source"])
            limit = WIDE_SIZE if "settings" in case and case["kind"] == "lossless" else CASE_SIZE[case["kind"]]
            path = checker.file(name, case["bytes"], None if case["kind"] == "jpeg" else limit)
            if not path:
                continue
            if case["kind"] == "lossless":
                checker.exact(name, path, source)
            elif case["kind"] == "jpeg":
                jpegs.append((os.path.getsize(path), case["bytes"]))
                checker.jpeg(name, path, source, os.path.join(CORPUS, "references", name + ".jxl"))
            else:
                back = checker.decoded(name, path, os.path.splitext(source)[1])
                if back and source.endswith(".pam") and alpha_samples(back) != alpha_samples(source):
                    checker.faults.append(f"{name}: the alpha is not the source's")
            if "profile" in case and case["kind"] == "lossy":
                checker.colours(name, path, os.path.join(CORPUS, "references", name + ".jxl"))
            elif "profile" in case:
                checker.profile(name, path, os.path.join(CORPUS, "cases", case["profile"]))
        if "lossless" in kinds:
            for name in (f"format-{entry}" for entry in FORMATS):
                source = os.path.join(directory, name + ".pam")
                path = checker.file(name, None, None)
                if path and os.path.isfile(source):
                    checker.exact(name, path, source)
                elif path:
                    checker.faults.append(f"{name}: the source {name}.pam is missing")
        if "jpeg" in kinds:
            reference = os.path.join(work, "reference.jxl")
            for row in document["recompressed"]:
                name, source = "recompressed-" + os.path.splitext(row["file"])[0], os.path.join(JPEGS, row["file"])
                if row["bytes"] is None:
                    if os.path.exists(os.path.join(directory, name + ".jxl")):
                        checker.faults.append(f"{name}: libjxl refuses this JPEG, so nothing may be written for it")
                    continue
                path = checker.file(name, row["bytes"], None)
                if path:
                    jpegs.append((os.path.getsize(path), row["bytes"]))
                    encode(tools, source, reference, None, 7)
                    checker.jpeg(name, path, source, reference)
            checker.total("recompressed JPEGs", jpegs, JPEG_TOTAL)
        groups = {}
        for row in document["photographs"]:
            if ("lossy" if row["distance"] else "lossless") not in kinds:
                continue
            name = f"{row['image']}-d{row['distance']}-e{row['effort']}"
            path = checker.file(name, row["bytes"], LOSSY_PICTURE if row["distance"] else None)
            if not path:
                continue
            source = os.path.join(PHOTOGRAPHS, row["image"] + ".png")
            change = 0
            if row["distance"]:
                if not checker.decoded(name, path, ".ppm"):
                    continue
                change = score(tools, source, path, work) - row["ssimulacra2"]
                checker.rows[-1]["score"] = change
                if change < LOSSY_PICTURE_SCORE:
                    checker.faults.append(f"{name}: score {change:+.3f}, under {LOSSY_PICTURE_SCORE}")
            else:
                checker.exact(name, path, photograph_ppm(row["image"], work))
            groups.setdefault((row["distance"], row["effort"]), []).append((os.path.getsize(path), row["bytes"], change))
        for (distance, effort), members in sorted(groups.items()):
            what = f"photographs at distance {distance}, effort {effort}"
            checker.total(what, [member[:2] for member in members], LOSSY_TOTAL if distance else LOSSLESS_TOTAL)
            mean = sum(member[2] for member in members) / len(members)
            if distance:
                print(f"{what}: mean score {mean:+.3f}, worst {min(member[2] for member in members):+.3f}")
                if mean < LOSSY_MEAN:
                    checker.faults.append(f"{what}: mean score {mean:+.3f}, under {LOSSY_MEAN}")
    for fault in checker.faults:
        print(fault, file=sys.stderr)
    if report:
        write(os.path.abspath(report), json.dumps(checker.rows, indent=1).encode())
    print(f"{len(checker.rows)} files checked, {len(checker.faults)} faults")
    return 1 if checker.faults else 0


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--out", metavar="DIR")
    mode.add_argument("--verify", action="store_true")
    mode.add_argument("--check", metavar="DIR")
    mode.add_argument("--inputs", action="store_true")
    parser.add_argument("--kinds", default="lossless,jpeg,lossy", help="with --check: the kinds, comma-separated")
    parser.add_argument("--report", metavar="FILE")
    args = parser.parse_args(argv)
    if args.inputs:
        inputs = (os.path.join(PHOTOGRAPHS, "**"), os.path.join(JPEGS, "**"), *PROFILES.values())
        print("\n".join(os.path.relpath(path, REPO).replace(os.sep, "/") for path in inputs))
        return 0
    if args.verify:
        return verify()
    if args.check:
        kinds = set(args.kinds.split(","))
        if not kinds or kinds - set(CASE_SIZE):
            parser.error(f"--kinds takes {', '.join(CASE_SIZE)}")
        return check_directory(args.check, kinds, args.report)
    build(args.out)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
