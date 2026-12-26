"""Writes the reference of the HEIC encoder, conformance/heic-encode: for each case of CASES the planes the encoder is
given, the HEVC stream Kvazaar 2.3.1 writes for them, and the decisions behind it. The C# encoder must write the same
slice NAL unit, byte for byte; its parameter sets are its own, since Kvazaar's describe a video. Needs
heic_encode_build.py and hevc_build.py's programs, which only --out builds when they are missing; Linux only.

    python3 tools/conformance/heic_encode_generate.py                 write the corpus
    python3 tools/conformance/heic_encode_generate.py --check         fail when a run now gives other bytes
    python3 tools/conformance/heic_encode_generate.py --out DIR       write the corpus into a new folder (generate.py)
    python3 tools/conformance/heic_encode_generate.py --inputs        the committed files it reads, one a line
    python3 tools/conformance/heic_encode_generate.py --random N [--seed S] [--keep DIR]
        N random pictures, sizes and settings through Kvazaar twice (vector and generic kernels) and both decoders;
        writes nothing but the inputs of a failure, or everything into DIR
    python3 tools/conformance/heic_encode_generate.py --judge DIR     each NAME.heic of DIR, written by the C# encoder,
        through libheif, beside the encoder's own reconstruction NAME.json {"width", "height", "depth", "planes": {"y",
        "u", "v", "a"}}: the size a viewer shows (after clap, irot and imir), the coded depth, and per plane the file has
        the SHA-256 of its samples before clap, irot and imir, row by row, two little-endian bytes each at any depth (a
        grid's planes cut to its output size). Each NAME.hevc of DIR, the Annex B stream of one coded picture, goes
        through HM and libde265, beside NAME.json {"depth", "chroma", "sha256"}: the SHA-256 of the planes in the layout
        of encode.json's reconstruction

For every case the generic and the vector kernels of Kvazaar must write one stream, and its own reconstruction must equal
what HM decodes and what libde265 decodes (dec265 aborts writing some 10-bit 4:0:0 pictures; HM alone judges those).

encode.json holds, per case: source (a PNG of avif-encode, or smooth, whose planes smooth_picture makes), depth, chroma
(420 or 400), qp, speed (slow or fast), the coded size, planes (references/*.yuv, no padding, two little-endian bytes a
sample at 10 bits), stream (references/*.hevc: VPS, SPS, PPS and one IDR slice, Annex B), reconstruction (the SHA-256 of
the decoded planes in the same layout) and ctus (references/*.ctus.gz where the case has one). alpha lists the straight
alpha planes libavif makes of alpha.png, in the layout of the planes. files lists the SHA-256 of every reference, a .gz
one's of its unpacked content, which zlib versions pack into different bytes; --check compares those files unpacked too.
lambda.json holds the bits of Kvazaar's lambda and its square root for each QP, as hexadecimal doubles.

A trace is a sequence of records, little-endian, no padding: kind (one byte), width (one byte), then
  S  SATD         ref w*w u16, prediction w*w u16, cost i32
  Q  one TU       colour, scan, transform skip, transform depth, sign hiding, RDOQ, QP: i32 each; lambda f64; contexts;
                  source, prediction w*w u16; coefficients, levels w*w i16; reconstruction w*w u16
  R  RDOQ         type (0 luma, 2 chroma), scan, transform depth, sign hiding, QP: i32; lambda f64; contexts;
                  coefficients, levels w*w i16
  C  level bits   type, scan, sign hiding, transform skip allowed: i32; contexts; levels w*w i16; bits f64; adapting i32;
                  contexts after
  M  rough modes  three most probable modes, transform skip allowed: i32; square root of lambda f64; contexts;
                  source w*w u16; left and top references 2w+1 u16 each (the corner first in both); count i32;
                  per mode, in its final order: mode i32, cost f64
  L  one CTU      width is the stage. x, y, width, height, 4:2:0: i32. Stage 0, after the search: reconstruction (Y, then
                  Cb and Cr) u16; contexts before it is coded; per 4x4 unit in raster order depth, transform depth,
                  part size, transform skip, luma mode, chroma mode, coded block flags (u16); levels of Y 4096 i16, then
                  Cb and Cr 1024 each, a TU's levels together in z-order. Stage 1: the samples the SAO search reads (all
                  but the right and bottom edges deblocked), then SAO for luma and for chroma: type, edge class, merge
                  left, merge up, two band positions, ten offsets: i32, 0 where the type or the plane uses none.
                  Stage 2: contexts after it is coded.
contexts are 169 bytes in HevcContexts' order, 0xff where an intra slice of Kvazaar holds none; but the 15 chroma states
of sig_coeff_flag stand at 122, where Kvazaar has them, and HevcContexts has them at 123."""

import argparse
import gzip
import hashlib
import json
import os
import random
import struct
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, HERE)

import avif_build  # noqa: E402
import generate  # noqa: E402
import heic_encode_build  # noqa: E402
import hevc_build  # noqa: E402

CONFORMANCE = os.path.join(REPO, "tests", "assets", "verification", "conformance")
OUT = os.path.join(CONFORMANCE, "heic-encode")
SOURCES = "../avif-encode/sources"
TIMEOUT_SECONDS = 600
BYTE_CAP = 8 * 1024 * 1024
SMOOTH_SIZE = (192, 128)
SPEEDS = {"slow": ["--rd", "2", "--pu-depth-intra", "1-4"], "fast": ["--rd", "1", "--pu-depth-intra", "1-4"]}
# One picture, no rate control, one thread, no wavefronts, and only tools whose result does not depend on memory Kvazaar
# leaves uninitialised (--tr-depth-intra 1 reads such memory, so the transform tree stays at its default).
FIXED = ["-n", "1", "-p", "1", "--gop", "0", "--no-info", "--hash", "none", "--no-psnr", "--intra-qp-offset", "0", "--owf",
         "0", "--no-wpp", "--threads", "0", "--signhide", "--rdoq", "--sao", "full"]

# source, depth, chroma, qp, speed
CASES = [
    *(("photo", depth, chroma, qp, speed) for depth in (8, 10) for chroma in (420, 400) for qp in (12, 25, 38)
      for speed in ("slow", "fast")),
    *(("graphic", depth, 420, qp, speed) for depth in (8, 10) for qp in (20, 32) for speed in ("slow", "fast")),
    *(("gradient", depth, chroma, 25, "slow") for depth in (8, 10) for chroma in (420, 400)),
    *(("odd", 8, chroma, qp, "slow") for chroma in (420, 400) for qp in (0, 51)),
    *(("odd", 10, 420, qp, "slow") for qp in (0, 51)),
    ("tiny", 8, 420, 25, "slow"), ("tiny", 10, 400, 25, "fast"), ("row", 8, 420, 25, "slow"), ("wide", 8, 420, 30, "slow"),
    ("alpha", 8, 420, 25, "slow"), ("gray8", 8, 400, 25, "slow"), ("gray16", 10, 400, 25, "slow"),
    ("rgb16", 10, 420, 25, "slow"),
    *(("smooth", depth, chroma, 25, speed) for depth in (8, 10) for chroma in (420, 400) for speed in ("slow", "fast")),
]
CTU_TRACES = {("photo", 8, 420, 25, "slow"), ("photo", 10, 420, 25, "slow"), ("photo", 8, 420, 25, "fast"),
              ("photo", 8, 400, 25, "slow"), ("graphic", 8, 420, 32, "slow"), ("odd", 8, 420, 0, "slow"),
              ("smooth", 8, 420, 25, "slow"), ("smooth", 8, 420, 25, "fast"), ("rgb16", 10, 420, 25, "slow")}
# Case to the calls skipped between two records. smooth has the 32x32 units of a 64x64 CU, whose transform depth is 1.
KERNEL_TRACES = {**{("photo", depth, 420, qp, "slow"): 31 for depth in (8, 10) for qp in (12, 38)},
                 ("smooth", 8, 420, 25, "slow"): 7}
ALPHA_DEPTHS = (8, 10)
SAO_BAND = 1


class GenerateError(Exception):
    pass


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def run(command, env=None):
    result = subprocess.run(command, capture_output=True, timeout=TIMEOUT_SECONDS, env={**os.environ, **(env or {})})
    if result.returncode != 0:
        raise GenerateError(f"{' '.join(command)} exited {result.returncode}: {result.stderr.decode(errors='replace')[-800:]}")
    return result.stdout


def read(path):
    with open(path, "rb") as f:
        return f.read()


def case_id(case):
    return "{}-{}-{}-q{}-{}".format(*case)


def planes(png, depth, chroma, work):
    out = os.path.join(work, "planes.yuv")
    info = json.loads(run([heic_encode_build.tool_path("heic_encode_planes"), png, "--depth", str(depth), "--yuv",
                           str(chroma), "--out", out]))
    return read(out), info


def smooth_picture(depth, chroma):
    """A flat area, a gentle ramp and one textured CTU: Kvazaar codes 64x64 CUs only in pictures this even, and none of
    the PNGs is."""
    one, samples = 1 << (depth - 8), []
    for plane in range(3 if chroma == 420 else 1):
        step = 1 if plane == 0 else 2
        for y in range(0, SMOOTH_SIZE[1], step):
            for x in range(0, SMOOTH_SIZE[0], step):
                if plane == 0:
                    value = 60 * one + (x - 64 + 2 * y) * one // 4 if x >= 64 else 60 * one
                    if x >= 128 and y >= 64:
                        value += ((x * x + 7 * x * y) % 64 - 32) * one
                else:
                    value = 100 * one + y * one // 4 if plane == 1 else 150 * one - x * one // 6
                samples.append(value)
    return bytes(samples) if depth == 8 else struct.pack(f"<{len(samples)}H", *samples)


def kvazaar(data, size, depth, chroma, qp, speed, work, traced=False, generic=False, env=None):
    """The stream and the reconstruction Kvazaar writes for the planes."""
    source, stream, reconstruction = (os.path.join(work, name) for name in ("in.yuv", "out.hevc", "out.yuv"))
    with open(source, "wb") as f:
        f.write(data)
    program = heic_encode_build.tool_path(f"kvazaar{depth}" + ("-trace" if traced else ""))
    run([program, "-i", source, "--input-res", f"{size[0]}x{size[1]}", "--input-bitdepth", str(depth), "--input-format",
         f"P{chroma}", *FIXED, *SPEEDS[speed], "--no-cpuid" if generic else "--cpuid", "-q", str(qp), "-o", stream,
         "--debug", reconstruction], env)
    return read(stream), read(reconstruction)


def decoded(stream, depth, chroma, work):
    """What HM and libde265 decode; libde265's is None where dec265 cannot write the picture."""
    source, hm, de265 = (os.path.join(work, name) for name in ("d.hevc", "hm.yuv", "de265.yuv"))
    with open(source, "wb") as f:
        f.write(stream)
    run([hevc_build.tool_path("TAppDecoder"), "-b", source, "-o", hm, "-d", "0"])
    try:
        run([hevc_build.tool_path("dec265"), "-q", "-o", de265, source])
    except GenerateError:
        if (depth, chroma) != (10, 400):
            raise
        return read(hm), None
    return read(hm), read(de265)


def encode(data, size, depth, chroma, qp, speed, work):
    """One case, with every check the module's text names."""
    stream, reconstruction = kvazaar(data, size, depth, chroma, qp, speed, work)
    generic, again = kvazaar(data, size, depth, chroma, qp, speed, work, generic=True)
    if generic != stream or again != reconstruction:
        raise GenerateError("the generic and the vector kernels wrote different streams")
    hm, de265 = decoded(stream, depth, chroma, work)
    if hm != reconstruction:
        raise GenerateError("HM decodes another picture than Kvazaar reconstructed")
    if de265 is not None and de265 != reconstruction:
        raise GenerateError("libde265 decodes another picture than Kvazaar reconstructed")
    return stream, reconstruction


def trace(data, size, depth, chroma, qp, speed, work, env, expected):
    path = os.path.join(work, "trace")
    stream, _ = kvazaar(data, size, depth, chroma, qp, speed, work, traced=True, generic=True,
                        env={"DARKRAISE_TRACE": path, **env})
    if stream != expected:
        raise GenerateError("the traced build wrote another stream")
    return read(path)


def packed(data):
    return gzip.compress(data, 9, mtime=0)


def records(data, kinds):
    """The offsets and widths of a trace's records, checked against its length; yields (kind, width, offset)."""
    at = 0
    while at < len(data):
        kind, width = chr(data[at]), data[at + 1]
        at += 2
        n, start = width * width, at
        if kind == "S":
            at += 4 * n + 4
        elif kind == "Q":
            at += 28 + 8 + 169 + 10 * n
        elif kind == "R":
            at += 20 + 8 + 169 + 4 * n
        elif kind == "C":
            at += 16 + 169 + 2 * n + 8 + 4 + 169
        elif kind == "M":
            at += 16 + 8 + 169 + 2 * n + 4 * (2 * width + 1)
            at += 4 + 12 * struct.unpack_from("<i", data, at)[0]
        elif kind == "L":
            _, _, w, h, colour = struct.unpack_from("<5i", data, at)
            samples = w * h * (3 if colour else 2) // 2 if colour else w * h
            at += 20
            if width == 2:
                at += 169
            else:
                at += 2 * samples
                at += 64 * (2 if colour else 1) if width == 1 else 169 + 8 * (w // 4) * (h // 4) + 8192 * (3 if colour else 2) // 2
        else:
            raise GenerateError(f"record {kind!r} at {start}")
        if kind in kinds:
            yield kind, width, start
    if at != len(data):
        raise GenerateError(f"the trace ends inside a record: {at} of {len(data)}")


def largest_cus(trace_content):
    """The 4x4 units of a CTU trace that lie in a 64x64 CU."""
    count = 0
    for _, stage, at in records(trace_content, "L"):
        if stage == 0:
            _, _, w, h, colour = struct.unpack_from("<5i", trace_content, at)
            cells = at + 20 + 2 * (w * h * 3 // 2 if colour else w * h) + 169
            count += sum(trace_content[cells + 8 * i] == 0 for i in range((w // 4) * (h // 4)))
    return count


def band_offsets(trace_content):
    """The CTUs of a trace with a band offset, for luma and for chroma."""
    counts = [0, 0]
    for _, stage, at in records(trace_content, "L"):
        if stage == 1:
            _, _, w, h, colour = struct.unpack_from("<5i", trace_content, at)
            sao = at + 20 + 2 * (w * h * 3 // 2 if colour else w * h)
            for i in range(2 if colour else 1):
                counts[i] += struct.unpack_from("<i", trace_content, sao + 64 * i)[0] == SAO_BAND
    return counts


def lambdas(work):
    """Kvazaar's lambda and its square root per QP, from the traced Q and M records of a small picture."""
    noise = random.Random(1)
    table = {}
    for depth in (8, 10):
        width = 1 if depth == 8 else 2
        data = b"".join(noise.randrange(1 << depth).to_bytes(width, "little") for _ in range(64 * 64 * 3 // 2))
        for qp in range(52):
            path = os.path.join(work, "lambda")
            kvazaar(data, (64, 64), depth, 420, qp, "slow", work, traced=True, generic=True,
                    env={"DARKRAISE_TRACE": path, "DARKRAISE_TRACE_MAX": "1"})
            found = {}
            content = read(path)
            for kind, _, at in records(content, "QM"):
                found[kind] = struct.unpack_from("<d", content, at + (28 if kind == "Q" else 16))[0]
            pair = [found["Q"].hex(), found["M"].hex()]
            if table.setdefault(qp, pair) != pair:
                raise GenerateError(f"lambda at QP {qp} depends on the bit depth")
    return [table[qp] for qp in range(52)]


def corpus(work):
    """{relative path: bytes} of the whole corpus."""
    files, cases, used, largest = {}, [], {}, dict.fromkeys(SPEEDS, 0)
    bands = [0, 0]
    for case in CASES:
        source, depth, chroma, qp, speed = case
        if source == "smooth":
            data, shown, size = smooth_picture(depth, chroma), SMOOTH_SIZE, SMOOTH_SIZE
        else:
            png = os.path.normpath(os.path.join(OUT, SOURCES, source + ".png"))
            used[source] = {"file": f"{SOURCES}/{source}.png", "sha256": sha256(read(png))}
            data, info = planes(png, depth, chroma, work)
            shown, size = (info["width"], info["height"]), (info["coded_width"], info["coded_height"])
        try:
            stream, reconstruction = encode(data, size, depth, chroma, qp, speed, work)
        except GenerateError as error:
            raise GenerateError(f"{case_id(case)}: {error}") from error
        name = f"references/{source}-{depth}-{chroma}.yuv"
        files[name] = data
        files[f"references/{case_id(case)}.hevc"] = stream
        entry = {"id": case_id(case), "source": source, "depth": depth, "chroma": chroma, "qp": qp, "speed": speed,
                 "width": shown[0], "height": shown[1], "codedWidth": size[0], "codedHeight": size[1],
                 "planes": name, "stream": f"references/{case_id(case)}.hevc", "reconstruction": sha256(reconstruction)}
        if case in CTU_TRACES:
            content = trace(data, size, depth, chroma, qp, speed, work,
                            {"DARKRAISE_TRACE_LCU": "1", "DARKRAISE_TRACE_STEP": "1000000000"}, stream)
            count = sum(1 for _ in records(content, "L"))
            if count != 3 * ((size[0] + 63) // 64) * ((size[1] + 63) // 64):
                raise GenerateError(f"{case_id(case)}: {count} CTU records")
            largest[speed] += largest_cus(content)
            bands = [a + b for a, b in zip(bands, band_offsets(content))]
            entry["ctus"] = f"references/{case_id(case)}.ctus.gz"
            files[entry["ctus"]] = packed(content)
        cases.append(entry)
    for speed, count in largest.items():
        if count == 0:
            raise GenerateError(f"no {speed} CTU trace holds a 64x64 CU")
    if 0 in bands:
        raise GenerateError(f"the CTU traces hold {bands[0]} luma and {bands[1]} chroma band offsets")
    alpha = []
    for depth in ALPHA_DEPTHS:
        png, out = os.path.normpath(os.path.join(OUT, SOURCES, "alpha.png")), os.path.join(work, "alpha.yuv")
        info = json.loads(run([heic_encode_build.tool_path("heic_encode_planes"), png, "--depth", str(depth), "--yuv", "420",
                               "--out", os.path.join(work, "planes.yuv"), "--alpha", out]))
        name = f"references/alpha-{depth}-alpha.yuv"
        files[name] = read(out)
        alpha.append({"source": "alpha", "depth": depth, "codedWidth": info["coded_width"],
                      "codedHeight": info["coded_height"], "planes": name})
    kernels = []
    for case, step in KERNEL_TRACES.items():
        source, depth, chroma, qp, speed = case
        entry = next(entry for entry in cases if entry["id"] == case_id(case))
        content = trace(files[entry["planes"]], (entry["codedWidth"], entry["codedHeight"]), depth, chroma, qp, speed, work,
                        {"DARKRAISE_TRACE_MAX": "12", "DARKRAISE_TRACE_STEP": str(step)}, files[entry["stream"]])
        name = f"references/{case_id(case)}.kernels.gz"
        files[name] = packed(content)
        kernels.append({"file": name, "depth": depth, "records": sum(1 for _ in records(content, "SQRCM"))})
    pins = heic_encode_build.load_pins()["kvazaar"]
    document = {
        "schemaVersion": 1,
        "reference": {"kvazaar": pins["version"], "hm": hevc_build.load_pins()["hm"]["version"]},
        "sources": [used[name] for name in sorted(used)],
        "files": [{"file": name, "sha256": sha256(generate.unpacked(name, content))}
                  for name, content in sorted(files.items())],
        "kernels": kernels,
        "alpha": alpha,
        "cases": sorted(cases, key=lambda entry: entry["id"]),
    }
    files["encode.json"] = (json.dumps(document, indent=2) + "\n").encode()
    files["lambda.json"] = (json.dumps(lambdas(work), indent=1) + "\n").encode()
    files["source.json"] = (json.dumps({
        "set": "commit",
        "byteCap": BYTE_CAP,
        "generator": "tools/conformance/heic_encode_generate.py",
        "sources": "conformance/avif-encode/sources, with their origin and licence in that folder's source.json",
        "kvazaar": " ".join(["kvazaar", *FIXED]),
        "speeds": {name: " ".join(options) for name, options in SPEEDS.items()},
        "archive": {"url": pins["url"], "sha256": pins["sha256"], "licence": pins["licence"]},
    }, indent=2) + "\n").encode()
    total = sum(map(len, files.values()))
    if total > BYTE_CAP:
        raise GenerateError(f"the corpus holds {total} bytes; its cap is {BYTE_CAP}")
    return files


def random_picture(rng, width, height, depth, chroma):
    """Blocks of flat colour, ramps and noise, so every block size and mode is reached; in a quarter of the pictures each
    plane is flat or one gentle ramp, which 64x64 CUs need."""
    top = (1 << depth) - 1
    even = rng.randrange(4) == 0
    result = []
    for plane in range(3 if chroma == 420 else 1):
        w, h = (width, height) if plane == 0 else (width // 2, height // 2)
        cell = max(w, h) if even else rng.choice((4, 8, 16, 32, 64))
        steepest = (top + 1) / 1024 if even else 6
        kinds = {}
        for y in range(h):
            for x in range(w):
                kind = kinds.setdefault((x // cell, y // cell),
                                        (rng.randrange(2 if even else 4), rng.randrange(top + 1),
                                         rng.uniform(-steepest, steepest), rng.uniform(-steepest, steepest)))
                value = kind[1]
                if kind[0] == 1:
                    value += kind[2] * (x % cell) + kind[3] * (y % cell)
                elif kind[0] == 2:
                    value += rng.gauss(0, top / 32)
                elif kind[0] == 3:
                    value = rng.randrange(top + 1)
                result.append(min(max(int(value), 0), top))
    return bytes(result) if depth == 8 else struct.pack(f"<{len(result)}H", *result)


def random_cases(count, seed, keep, work):
    failures = 0
    for index in range(count):
        rng = random.Random(f"{seed}-{index}")
        size = (2 * rng.randint(1, 100), 2 * rng.randint(1, 100))
        depth, chroma, qp, speed = rng.choice((8, 10)), rng.choice((420, 400)), rng.randrange(52), rng.choice(("slow", "fast"))
        name = f"random-{seed}-{index}-{size[0]}x{size[1]}-{depth}-{chroma}-q{qp}-{speed}"
        data = random_picture(rng, *size, depth, chroma)
        try:
            stream, _ = encode(data, size, depth, chroma, qp, speed, work)
        except GenerateError as error:
            failures += 1
            stream = None
            print(f"{name}: {error}")
        if keep:
            os.makedirs(keep, exist_ok=True)
            for suffix, content in ((".yuv", data), (".hevc", stream)):
                if content is not None:
                    with open(os.path.join(keep, name + suffix), "wb") as f:
                        f.write(content)
    print(f"{count} random cases, {failures} failed")
    return 1 if failures else 0


def judge_file(path, expected):
    """What is wrong with a HEIC file as libheif reads it, or None. heif-dec cannot judge the samples: its Y4M output has 8
    bits a sample and alpha composited into the colour."""
    info = run([hevc_build.tool_path("heif-info"), path]).decode()
    if f"image: {expected['width']}x{expected['height']} " not in info:
        return f"libheif reads another size than {expected['width']}x{expected['height']}"
    with tempfile.TemporaryDirectory(prefix="heic-judge-") as work:
        facts = json.loads(run([hevc_build.tool_path("heic_reference"), "facts", path, work]))
        decoded_planes = {plane["channel"]: plane for plane in facts["image"]["planes"]}
        if set(decoded_planes) != set(expected["planes"]):
            return f"libheif decodes the planes {sorted(decoded_planes)}, the encoder wrote {sorted(expected['planes'])}"
        for channel, plane in decoded_planes.items():
            if plane["depth"] != expected["depth"]:
                return f"plane {channel} has {plane['depth']} bits, not {expected['depth']}"
            if sha256(read(os.path.join(work, plane["file"]))) != expected["planes"][channel]:
                return f"libheif decodes another plane {channel} than the encoder reconstructed"
    return None


def judge(folder):
    failures = 0
    names = sorted(name for name in os.listdir(folder) if name.endswith((".heic", ".hevc")))
    if not names:
        raise GenerateError(f"no .heic or .hevc file in {folder}")
    for name in names:
        path = os.path.join(folder, name)
        with open(os.path.splitext(path)[0] + ".json", encoding="utf-8") as f:
            expected = json.load(f)
        if name.endswith(".hevc"):
            with tempfile.TemporaryDirectory(prefix="heic-judge-") as work:
                results = decoded(read(path), expected["depth"], expected["chroma"], work)
            for decoder, planes_decoded in zip(("HM", "libde265"), results):
                if planes_decoded is not None and sha256(planes_decoded) != expected["sha256"]:
                    failures += 1
                    print(f"{name}: {decoder} decodes another picture than the encoder reconstructed")
            continue
        problem = judge_file(path, expected)
        if problem:
            failures += 1
            print(f"{name}: {problem}")
    print(f"{len(names)} files, {failures} failed")
    return 1 if failures else 0


def inputs():
    folder = os.path.relpath(os.path.join(OUT, SOURCES), REPO).replace(os.sep, "/")
    return [f"{folder}/{name}.png" for name in sorted({case[0] for case in CASES} - {"smooth"})]


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--out", metavar="DIR")
    parser.add_argument("--inputs", action="store_true")
    parser.add_argument("--random", type=int, metavar="N")
    parser.add_argument("--seed", default="1")
    parser.add_argument("--keep", metavar="DIR")
    parser.add_argument("--judge", metavar="DIR")
    args = parser.parse_args(argv)
    if args.inputs:
        print("\n".join(inputs()))
        return 0
    if args.out:
        if os.path.lexists(args.out):
            print(f"out-dir exists: {args.out}", file=sys.stderr)
            return 1
        try:
            heic_encode_build.build(heic_encode_build.load_pins())
            hevc_build.build(hevc_build.load_pins())
        except (hevc_build.BuildError, avif_build.BuildError, generate.GenerateError) as error:
            print(error, file=sys.stderr)
            return 1
    problems = heic_encode_build.check(heic_encode_build.load_pins()) + hevc_build.check(hevc_build.load_pins())
    if problems:
        print("\n".join(problems), file=sys.stderr)
        return 1
    try:
        if args.judge:
            return judge(args.judge)
        with tempfile.TemporaryDirectory(prefix="heic-encode-") as work:
            if args.random:
                return random_cases(args.random, args.seed, args.keep, work)
            files = corpus(work)
    except GenerateError as error:
        print(error, file=sys.stderr)
        return 1
    if args.check:
        differing = [name for name, content in files.items()
                     if not os.path.isfile(os.path.join(OUT, name))
                     or not generate.same_content(name, read(os.path.join(OUT, name)), content)]
        for name in differing:
            print(f"{name} differs", file=sys.stderr)
        return 1 if differing else 0
    out = os.path.abspath(args.out or OUT)
    for name, content in files.items():
        path = os.path.join(out, name)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as f:
            f.write(content)
    print(f"{len(files)} files, {sum(map(len, files.values()))} bytes in {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
