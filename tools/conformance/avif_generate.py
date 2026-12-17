"""The avif-encode conformance corpus (generate.py avif-encode dispatches here).

avif_generate.py --out DIR [--random N --seed S]: builds the pinned references (avif_build.py) and avif-encode-host,
writes the sources (PNG, stored deflate so that every zlib writes the same bytes) from fixed seeds and the
webp-encode corpus's photograph, encodes every case of CASES with the host, decodes each file with dav1d and libaom
(avif_reference decode) and fails unless both decodes equal the encoder's reconstruction byte for byte, runs libavif's
own encoder on each still case's settings (avif_reference avifenc --psnr) and writes encode.json, source.json, sources/
and references/<id>.json. --random N --seed S then encodes N seeded random cases the same way, checks them and
discards them. avif_generate.py --inputs prints the files of other corpora it reads.
"""

import argparse
import hashlib
import json
import os
import random
import shutil
import struct
import subprocess
import sys
import tempfile
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, HERE)

import avif_build  # noqa: E402
import generate  # noqa: E402

PHOTO = "tests/assets/verification/conformance/webp-encode/sources/photo.pam"
HOST_PROJECT = os.path.join(HERE, "avif-encode-host", "avif-encode-host.csproj")
HOST_BUILD_TIMEOUT_SECONDS = 900
TOOL_TIMEOUT_SECONDS = 600
QUALITIES = (30, 50, 70, 90)
FLOOR_SOURCES = ("photo", "gradient", "graphic")


def png(path, width, height, channels, depth, samples):
    """Writes a PNG of gray (1), RGB (3) or RGBA (4) samples (row-major, channel-interleaved) at 8 or 16 bits."""
    colour = {1: 0, 3: 2, 4: 6}[channels]
    raw = bytearray()
    for y in range(height):
        raw.append(0)
        row = samples[y * width * channels:(y + 1) * width * channels]
        raw += bytes(row) if depth == 8 else b"".join(struct.pack(">H", v) for v in row)
    stored = bytearray(b"\x78\x01")
    for at in range(0, max(len(raw), 1), 65535):
        block = raw[at:at + 65535]
        stored += struct.pack("<BHH", 1 if at + 65535 >= len(raw) else 0, len(block), 0xFFFF ^ len(block)) + block
    stored += struct.pack(">I", zlib.adler32(bytes(raw)))

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, depth, colour, 0, 0, 0))
                + chunk(b"IDAT", bytes(stored)) + chunk(b"IEND", b""))


def gradient(width, height, channels, depth, seed):
    """Diagonal gradients per channel with seeded noise; alpha a soft radial ramp."""
    rng = random.Random(seed)
    top = (1 << depth) - 1
    out = []
    for y in range(height):
        for x in range(width):
            for c in range(channels):
                if c == 3:
                    d = abs(x - width // 2) + abs(y - height // 2)
                    v = max(0, top - d * top // max(1, (width + height) // 2))
                else:
                    v = ((x * (3 + c) + y * (5 - c)) * top) // max(1, 4 * (width + height)) + rng.randint(-6, 6) * (top // 255)
                out.append(min(top, max(0, v)))
    return out


def graphic(width, height, channels, seed):
    """Flat rectangles of a few levels with sharp edges and a thin line every 24 rows, 8-bit."""
    rng = random.Random(seed)
    levels = [rng.randrange(256) for _ in range(64)]
    out = []
    for y in range(height):
        for x in range(width):
            cell = (x // 20) * 7 + (y // 12) * 13
            for c in range(channels):
                out.append(255 if y % 24 == 0 else levels[(cell + c * 5) % 64])
    return out


def photo():
    """The webp-encode photograph (an 8-bit RGB_ALPHA PAM) as RGB: (width, height, samples)."""
    with open(os.path.join(ROOT, PHOTO), "rb") as f:
        data = f.read()
    end = data.index(b"ENDHDR\n")
    fields = dict(line.split(" ", 1) for line in data[3:end].decode("ascii").split("\n") if line and not line.startswith("#"))
    width, height, depth = int(fields["WIDTH"]), int(fields["HEIGHT"]), int(fields["DEPTH"])
    if fields.get("MAXVAL") != "255" or depth not in (3, 4):
        raise generate.GenerateError("the avif-encode photograph must be an 8-bit RGB or RGBA PAM")
    pixels = data[end + len(b"ENDHDR\n"):]
    return width, height, [pixels[i] for i in range(width * height * depth) if i % depth < 3]


def sources():
    """name -> (width, height, channels, depth, samples), every source of the corpus."""
    pw, ph, pixels = photo()
    table = {
        "photo": (pw, ph, 3, 8, pixels),
        "gradient": (96, 64, 3, 8, gradient(96, 64, 3, 8, 3701)),
        "graphic": (128, 96, 3, 8, graphic(128, 96, 3, 3702)),
        "tiny": (1, 1, 3, 8, [200, 40, 90]),
        "row": (61, 1, 3, 8, gradient(61, 1, 3, 8, 3703)),
        "odd": (67, 45, 3, 8, gradient(67, 45, 3, 8, 3704)),
        "wide": (2056, 8, 3, 8, gradient(2056, 8, 3, 8, 3705)),
        "gray8": (64, 48, 1, 8, gradient(64, 48, 1, 8, 3706)),
        "gray16": (64, 48, 1, 16, gradient(64, 48, 1, 16, 3707)),
        "alpha": (80, 56, 4, 8, gradient(80, 56, 4, 8, 3708)),
        "rgb16": (72, 40, 3, 16, gradient(72, 40, 3, 16, 3709)),
    }
    for i in range(3):
        table[f"anim-{i}"] = (64, 48, 3, 8, gradient(64, 48, 3, 8, 3710 + i))
    return table


def case(case_id, files, **options):
    return {"id": case_id, "files": [f"sources/{name}.png" for name in files], **options}


def cases():
    """The corpus cases of spec section 8, sorted by id."""
    rows = []
    for name in FLOOR_SOURCES:
        for speed in (6, 9):
            for quality in QUALITIES:
                rows.append(case(f"floor-{name}-q{quality}-s{speed}", [name], quality=quality, speed=speed))
    rows += [
        case("size-1x1", ["tiny"], quality=60, speed=6),
        case("size-row", ["row"], quality=60, speed=6),
        case("size-odd-s6", ["odd"], quality=60, speed=6),
        case("size-odd-s9", ["odd"], quality=60, speed=9),
        case("size-wide-level", ["wide"], quality=60, speed=9),
        case("gray8", ["gray8"], quality=60, speed=6),
        case("gray16-d10", ["gray16"], quality=60, speed=6, depth=10),
        case("gray16-d12", ["gray16"], quality=60, speed=9, depth=12),
        case("gray8-lossless", ["gray8"], lossless=True, speed=6),
        case("alpha-q60", ["alpha"], quality=60, speed=6),
        case("alpha-aq30", ["alpha"], quality=70, alpha_quality=30, speed=9),
        case("alpha-lossless", ["alpha"], lossless=True, speed=6),
        case("rgb16-d10-444", ["rgb16"], quality=60, speed=6, depth=10, layout="444"),
        case("rgb16-d12-422", ["rgb16"], quality=60, speed=9, depth=12, layout="422"),
        case("layout-422", ["gradient"], quality=60, speed=6, layout="422"),
        case("layout-444", ["gradient"], quality=60, speed=6, layout="444"),
        case("matrix-bt709", ["gradient"], quality=60, speed=6, matrix="bt709"),
        case("matrix-bt2020ncl", ["gradient"], quality=60, speed=9, matrix="bt2020ncl"),
        case("matrix-identity", ["gradient"], quality=60, speed=6, matrix="identity", layout="444"),
        case("range-limited", ["gradient"], quality=60, speed=6, range="limited"),
        case("quality-100", ["gradient"], quality=100, speed=6),
        case("lossless-rgb", ["graphic"], lossless=True, speed=9),
        case("anim-3", ["anim-0", "anim-1", "anim-2"], quality=60, speed=9, delay_ms=100),
    ]
    return sorted(rows, key=lambda row: row["id"])


def avifenc_arguments(row, source):
    """avif_reference avifenc's settings for a still case, as libavif reads the PNG, or None for a sequence."""
    if len(row["files"]) != 1:
        return None
    _, _, channels, bits, _ = source
    depth = row.get("depth", 8 if bits == 8 else 12)
    layout = "400" if channels == 1 else ("444" if row.get("lossless") else row.get("layout", "420"))
    matrix = "identity" if row.get("lossless") and channels != 1 else row.get("matrix", "bt601")
    args = ["--speed", str(row.get("speed", 6)), "--depth", str(depth), "--yuv", layout, "--matrix", matrix,
            "--range", row.get("range", "full")]
    if row.get("lossless"):
        args.append("--lossless")
    else:
        args += ["--quality", str(row.get("quality", 60))]
        if "alpha_quality" in row:
            args += ["--quality-alpha", str(row["alpha_quality"])]
    return args


def sha256_file(path):
    with open(path, "rb") as f:
        return hashlib.sha256(f.read()).hexdigest()


def run(command, timeout=TOOL_TIMEOUT_SECONDS):
    result = subprocess.run(command, capture_output=True, text=True, timeout=timeout)
    if result.returncode != 0:
        raise generate.GenerateError(f"{os.path.basename(command[0])} failed ({result.returncode}): {result.stderr.strip()}")
    return result.stdout


def build_host(work):
    out = os.path.join(work, "host")
    run(["timeout", str(HOST_BUILD_TIMEOUT_SECONDS), "dotnet", "build", HOST_PROJECT, "-c", "Release", "-o", out, "-m:2",
         "--disable-build-servers", "-nologo", "-v:q"], timeout=HOST_BUILD_TIMEOUT_SECONDS + 60)
    return ["dotnet", os.path.join(out, "avif-encode-host.dll")]


def encode_and_check(host, tool, rows, root, work, table):
    """Encodes rows from root with the host, checks both decoders against the reconstruction, returns references."""
    os.makedirs(work, exist_ok=True)
    listing = os.path.join(work, "cases.json")
    with open(listing, "w", encoding="utf-8") as f:
        json.dump(rows, f)
    out = os.path.join(work, "out")
    statuses = {}
    for line in run(host + ["--cases", listing, "--out", out, "--sources", root], timeout=7200).splitlines():
        entry = json.loads(line)
        statuses[entry["id"]] = entry["status"]
    references = {}
    for row in rows:
        case_id = row["id"]
        if statuses.get(case_id) != "Written":
            raise generate.GenerateError(f"{case_id}: the host did not write it")
        encoded = os.path.join(out, f"{case_id}.avif")
        colour = os.path.join(out, f"{case_id}.y4m")
        alpha = os.path.join(out, f"{case_id}.alpha.y4m")
        reference = {"id": case_id, "bytes": os.path.getsize(encoded), "file_sha256": sha256_file(encoded),
                     "reconstruction_sha256": sha256_file(colour)}
        if os.path.exists(alpha):
            reference["alpha_reconstruction_sha256"] = sha256_file(alpha)
        for decoder in ("dav1d", "aom"):
            decoded = os.path.join(work, f"{case_id}-{decoder}.y4m")
            command = [tool, "decode", encoded, "--decoder", decoder, "--out", decoded]
            if os.path.exists(alpha):
                command += ["--alpha", decoded + ".alpha"]
            run(command)
            reference[f"{decoder}_sha256"] = sha256_file(decoded)
            if reference[f"{decoder}_sha256"] != reference["reconstruction_sha256"]:
                raise generate.GenerateError(f"{case_id}: {decoder} decodes colour other than the reconstruction")
            if os.path.exists(alpha):
                reference[f"{decoder}_alpha_sha256"] = sha256_file(decoded + ".alpha")
                if reference[f"{decoder}_alpha_sha256"] != reference["alpha_reconstruction_sha256"]:
                    raise generate.GenerateError(f"{case_id}: {decoder} decodes alpha other than the reconstruction")
        arguments = avifenc_arguments(row, table[os.path.basename(row["files"][0])[:-4]])
        reference["avifenc"] = None
        if arguments is not None:
            source = os.path.join(root, row["files"][0])
            reference["avifenc"] = json.loads(
                run([tool, "avifenc", source, *arguments, "--out", os.path.join(work, f"{case_id}-avifenc.avif"), "--psnr"]))
        references[case_id] = reference
    return references


def write_json(path, value):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(value, f, indent=2, sort_keys=False)
        f.write("\n")


def write_sources(root, table, names):
    os.makedirs(os.path.join(root, "sources"), exist_ok=True)
    for name in names:
        width, height, channels, depth, samples = table[name]
        png(os.path.join(root, "sources", f"{name}.png"), width, height, channels, depth, samples)


def random_rows(count, seed):
    """count seeded random cases over seeded random sources: (rows, table)."""
    rng = random.Random(seed)
    rows, table = [], {}
    for i in range(count):
        name = f"random-{i}"
        width, height = rng.randint(1, 140), rng.randint(1, 100)
        channels = rng.choice((1, 3, 4))
        depth = rng.choice((8, 16))
        table[name] = (width, height, channels, depth, gradient(width, height, channels, depth, rng.randrange(1 << 30)))
        options = {"speed": rng.choice((6, 9))}
        if rng.random() < 0.15:
            options["lossless"] = True
        else:
            options["quality"] = rng.randint(0, 100)
            options["layout"] = rng.choice(("420", "422", "444"))
            options["matrix"] = rng.choice(("bt601", "bt709", "bt2020ncl"))
            options["range"] = rng.choice(("full", "limited"))
        if depth == 16:
            options["depth"] = rng.choice((10, 12))
        rows.append(case(name, [name], **options))
    return rows, table


def main(argv):
    parser = argparse.ArgumentParser(prog="avif_generate.py")
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--out")
    mode.add_argument("--inputs", action="store_true")
    parser.add_argument("--random", type=int, default=0)
    parser.add_argument("--seed", type=int, default=20261211)
    args = parser.parse_args(argv)
    if args.inputs:
        print(PHOTO)
        return 0
    pins = avif_build.load_pins()
    if avif_build.check(pins):
        avif_build.build(pins)
    tool = avif_build.reference_path(pins)
    out = os.path.abspath(args.out)
    if os.path.lexists(out):
        raise generate.GenerateError(f"out-dir exists: {out}")
    with tempfile.TemporaryDirectory() as work:
        host = build_host(work)
        table = sources()
        rows = cases()
        stage = os.path.join(work, "corpus")
        write_sources(stage, table, sorted(table))
        references = encode_and_check(host, tool, rows, stage, os.path.join(work, "encode"), table)
        os.makedirs(os.path.join(stage, "references"))
        for case_id, reference in references.items():
            write_json(os.path.join(stage, "references", f"{case_id}.json"), reference)
        write_json(os.path.join(stage, "encode.json"), {
            "schemaVersion": 1,
            "reference": {"libavif": pins["libavif"]["version"], "libaom": pins["libaom"]["version"],
                          "dav1d": pins["dav1d"]["version"]},
            "files": [{"file": f"sources/{name}.png", "sha256": sha256_file(os.path.join(stage, "sources", f"{name}.png"))}
                      for name in sorted(table)],
            "cases": rows,
        })
        write_json(os.path.join(stage, "source.json"), {
            "set": "commit",
            "byteCap": 33554432,
            "generator": "tools/conformance/avif_generate.py",
            "photo": PHOTO,
            "avifenc": "avif_reference avifenc: libavif with libaom, tune=psnr, palette and intrabc off, CDEF on, "
                       "delta q off, one thread",
        })
        if args.random:
            random_cases, random_table = random_rows(args.random, args.seed)
            scratch = os.path.join(work, "random")
            write_sources(scratch, random_table, sorted(random_table))
            encode_and_check(host, tool, random_cases, scratch, os.path.join(work, "random-encode"), random_table)
            print(f"random: {len(random_cases)} cases checked (seed {args.seed})")
        shutil.copytree(stage, out)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv[1:]))
    except (generate.GenerateError, OSError, ValueError, KeyError, subprocess.TimeoutExpired) as error:
        print(f"::error::{error}", file=sys.stderr)
        sys.exit(1)
