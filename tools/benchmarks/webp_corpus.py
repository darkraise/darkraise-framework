#!/usr/bin/env python3
"""Builds the benchmark.webp corpus of the WebP codec spec from the benchmark.png photographs.

webp_corpus.py [--png-dir DIR] [--out DIR] [--reference COMMAND]

Builds webp_encode_reference (generate.py's libwebp-optroutines recipe: libwebp 1.6.0 with spec Ruling 12's
configuration) unless --reference gives a command that runs a built one, encodes every photograph lossy, lossless and
lossy under a generated alpha mask at quality 75 and effort 4, three 8-frame pans and one 60-frame sprite animation,
then replaces <out>/images with the files and writes <out>/source.json: the photographs' origin and licence, the
encoder, and each file's kind, derivedFrom, options, frames, size and SHA-256. The defaults are the committed
tests/assets/verification/benchmark/png/images and tests/assets/verification/benchmark/webp.
"""

import argparse
import hashlib
import json
import math
import os
import shlex
import shutil
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
BENCHMARK = os.path.join(ROOT, "tests", "assets", "verification", "benchmark")
ENCODE_SOURCE = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "webp-encode", "source.json")
sys.path.insert(0, os.path.join(ROOT, "tools", "conformance"))
import generate  # noqa: E402

LFS_VERSION = b"version https://git-lfs.github.com/spec/v1"
PAN_SOURCES = ("kodim03", "kodim13", "kodim23")
PAN_FRAMES, PAN_WINDOW, PAN_CROP, PAN_DELAY_MS = 8, 384, 512, 100
SPRITE_SOURCE = "kodim05"
SPRITE_FRAMES, SPRITE_DELAY_MS, SPRITE_WIDTH, SPRITE_HEIGHT, SPRITE_SIDE, HOLE_SIDE = 60, 40, 192, 128, 16, 64
SPRITE_PALETTE = ((230, 25, 75), (60, 180, 75), (255, 225, 25), (0, 130, 200),
                  (245, 130, 48), (145, 30, 180), (70, 240, 240), (240, 50, 230))

ALPHA = ("the photograph under a generated alpha mask: opaque inside the ellipse of 0.8 times the half-sides, fading "
         "linearly in radius to transparent at the inscribed ellipse, transparent outside; encoded lossy")
PAN = (f"each frame a {PAN_WINDOW}x{PAN_WINDOW} window moving diagonally across the centre {PAN_CROP}x{PAN_CROP} crop "
       f"of the photograph, offset (128 k) // 7 on both axes; {PAN_FRAMES} frames of {PAN_DELAY_MS} ms, looping; "
       "encoded lossy")
SPRITE = (f"a {SPRITE_SIDE}x{SPRITE_SIDE} sprite of 8 colours crossing the centre {SPRITE_WIDTH}x{SPRITE_HEIGHT} crop "
          f"of the photograph, which has a transparent {HOLE_SIDE}x{HOLE_SIDE} hole in its middle; the sprite's corner "
          f"at ((176 k) // 59, (112 k) // 59); {SPRITE_FRAMES} frames of {SPRITE_DELAY_MS} ms, looping; encoded "
          "lossless")


def sha256(path):
    with open(path, "rb") as f:
        return hashlib.sha256(f.read()).hexdigest()


def read_rgba(png, work):
    """The photograph's RGBA pixels: generate.write_pam converts the PNG, then an RGB PAM gains opaque alpha."""
    pam = os.path.join(work, "decoded.pam")
    generate.write_pam(png, pam)
    with open(pam, "rb") as f:
        data = f.read()
    end = data.index(b"ENDHDR\n")
    fields = dict(line.split(" ", 1) for line in data[3:end].decode("ascii").splitlines() if " " in line)
    width, height, depth = int(fields["WIDTH"]), int(fields["HEIGHT"]), int(fields["DEPTH"])
    if int(fields["MAXVAL"]) != 255 or depth not in (3, 4):
        raise generate.GenerateError(f"{png}: expected an 8-bit RGB or RGBA image")
    pixels = data[end + len(b"ENDHDR\n"):]
    if depth == 3:
        rgba = bytearray(width * height * 4)
        rgba[0::4], rgba[1::4], rgba[2::4] = pixels[0::3], pixels[1::3], pixels[2::3]
        rgba[3::4] = b"\xff" * (width * height)
        pixels = bytes(rgba)
    return width, height, pixels


def write_rgba_pam(path, width, height, rgba):
    with open(path, "wb") as f:
        f.write(f"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n".encode("ascii"))
        f.write(rgba)


def crop(width, rgba, left, top, crop_width, crop_height):
    rows = [rgba[((top + y) * width + left) * 4:((top + y) * width + left + crop_width) * 4] for y in range(crop_height)]
    return b"".join(rows)


def masked(width, height, rgba):
    out = bytearray(rgba)
    for y in range(height):
        dy = (2 * y + 1 - height) / height
        for x in range(width):
            dx = (2 * x + 1 - width) / width
            r = math.sqrt(dx * dx + dy * dy)
            alpha = 255 if r <= 0.8 else 0 if r >= 1.0 else round((1.0 - r) / 0.2 * 255)
            out[(y * width + x) * 4 + 3] = alpha
    return bytes(out)


def pan_frames(width, height, rgba):
    left, top = (width - PAN_CROP) // 2, (height - PAN_CROP) // 2
    return [crop(width, rgba, left + (128 * k) // 7, top + (128 * k) // 7, PAN_WINDOW, PAN_WINDOW)
            for k in range(PAN_FRAMES)]


def sprite_frames(width, height, rgba):
    background = bytearray(crop(width, rgba, (width - SPRITE_WIDTH) // 2, (height - SPRITE_HEIGHT) // 2,
                                SPRITE_WIDTH, SPRITE_HEIGHT))
    hole_left, hole_top = (SPRITE_WIDTH - HOLE_SIDE) // 2, (SPRITE_HEIGHT - HOLE_SIDE) // 2
    for y in range(hole_top, hole_top + HOLE_SIDE):
        at = (y * SPRITE_WIDTH + hole_left) * 4
        background[at:at + HOLE_SIDE * 4] = bytes(HOLE_SIDE * 4)
    frames = []
    for k in range(SPRITE_FRAMES):
        frame = bytearray(background)
        left, top = (176 * k) // 59, (112 * k) // 59
        for sy in range(SPRITE_SIDE):
            for sx in range(SPRITE_SIDE):
                colour = SPRITE_PALETTE[((sx // 4) + 2 * (sy // 4)) % len(SPRITE_PALETTE)]
                at = ((top + sy) * SPRITE_WIDTH + left + sx) * 4
                frame[at:at + 4] = bytes(colour) + b"\xff"
        frames.append(bytes(frame))
    return frames


def encode(tool, work, name, sources, durations, options):
    """Writes one case file for webp_encode_reference, runs it and returns the encoded file's path."""
    case = {"id": name, "source": sources if len(sources) > 1 else sources[0], "durationsMs": durations,
            "options": options, "metadata": None, "orientation": 1, "format": "Rgba8"}
    case_path = os.path.join(work, f"{name}.json")
    with open(case_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(case, f)
    out = os.path.join(work, "out", f"{name}.webp")
    generate.run(tool + [case_path, out], timeout=600)
    return out


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--png-dir", default=os.path.join(BENCHMARK, "png", "images"))
    parser.add_argument("--out", default=os.path.join(BENCHMARK, "webp"))
    parser.add_argument("--reference", help="a command that runs a built webp_encode_reference")
    args = parser.parse_args(argv)

    names = sorted(os.listdir(args.png_dir))
    for name in names:
        with open(os.path.join(args.png_dir, name), "rb") as f:
            if f.read(len(LFS_VERSION)) == LFS_VERSION:
                print(f"webp_corpus.py: {name} is an LFS pointer; fetch benchmark/png first", file=sys.stderr)
                return 1
    with open(os.path.join(os.path.dirname(args.png_dir), "source.json"), encoding="utf-8") as f:
        png_source = json.load(f)

    work = tempfile.mkdtemp(prefix="webp-corpus-")
    try:
        if args.reference:
            tool = shlex.split(args.reference)
        else:
            with open(ENCODE_SOURCE, encoding="utf-8") as f:
                tool = [generate.build_libwebp_optroutines(json.load(f))]
        version = generate.run(tool + ["--version"]).stdout.strip()
        os.makedirs(os.path.join(work, "out"))
        still = dict(generate.WEBP_ENCODE_DEFAULTS, quality=75, effort=4)
        records = []

        def add(kind, name, sources, durations, options, description=None):
            path = encode(tool, work, name, sources, durations, options)
            record = {"name": os.path.basename(path), "kind": kind,
                      "derivedFrom": f"benchmark/png/images/{source_name}.png", "options": options,
                      "frames": len(sources)}
            if durations:
                record["durationsMs"] = durations
            if description:
                record["description"] = description
            records.append(record)

        for png in names:
            source_name = os.path.splitext(png)[0]
            width, height, rgba = read_rgba(os.path.join(args.png_dir, png), work)
            opaque = f"{source_name}.pam"
            write_rgba_pam(os.path.join(work, opaque), width, height, rgba)
            add("lossy", f"{source_name}-lossy", [opaque], None, dict(still, lossless=False))
            add("lossless", f"{source_name}-lossless", [opaque], None, dict(still, lossless=True))
            alpha = f"{source_name}-alpha.pam"
            write_rgba_pam(os.path.join(work, alpha), width, height, masked(width, height, rgba))
            add("alpha", f"{source_name}-alpha", [alpha], None, dict(still, lossless=False), ALPHA)
            if source_name in PAN_SOURCES:
                frames = []
                for k, frame in enumerate(pan_frames(width, height, rgba)):
                    frames.append(f"pan-{source_name}-{k}.pam")
                    write_rgba_pam(os.path.join(work, frames[-1]), PAN_WINDOW, PAN_WINDOW, frame)
                add("pan", f"pan-{source_name}", frames, [PAN_DELAY_MS] * PAN_FRAMES, dict(still, lossless=False), PAN)
            if source_name == SPRITE_SOURCE:
                frames = []
                for k, frame in enumerate(sprite_frames(width, height, rgba)):
                    frames.append(f"sprite-{k}.pam")
                    write_rgba_pam(os.path.join(work, frames[-1]), SPRITE_WIDTH, SPRITE_HEIGHT, frame)
                add("sprite", "sprite", frames, [SPRITE_DELAY_MS] * SPRITE_FRAMES, dict(still, lossless=True), SPRITE)

        images = os.path.join(args.out, "images")
        shutil.rmtree(images, ignore_errors=True)
        shutil.copytree(os.path.join(work, "out"), images)
        for record in records:
            path = os.path.join(images, record["name"])
            record["size"] = os.path.getsize(path)
            record["sha256"] = sha256(path)
        corpus = {"schemaVersion": 1,
                  "origin": f"{png_source['origin']} (the benchmark.png photographs)",
                  "licence": png_source["licence"],
                  "licenceSource": png_source["licenceSource"],
                  "encoder": f"{version}: webp_encode_reference (tools/conformance/webp_encode_reference.c, spec "
                             "Ruling 12's configuration), quality 75 and effort 4",
                  "files": sorted(records, key=lambda r: r["name"])}
        with open(os.path.join(args.out, "source.json"), "w", encoding="utf-8", newline="\n") as f:
            json.dump(corpus, f, indent=2)
            f.write("\n")
    except generate.GenerateError as error:
        print(f"webp_corpus.py: {error}", file=sys.stderr)
        return 1
    finally:
        shutil.rmtree(work, ignore_errors=True)
    print(f"webp_corpus.py: wrote {len(corpus['files'])} files to {images}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
