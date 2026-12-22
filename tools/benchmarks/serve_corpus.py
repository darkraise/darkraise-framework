#!/usr/bin/env python3
"""Builds the benchmark.serve corpus of the serving spec's serve.jpeg.tiers row from the benchmark.png photographs.

serve_corpus.py [--png-dir DIR] [--profile FILE] [--out DIR]

Writes one 6000x4000 JPEG, mosaic-6000x4000.jpg: an 8x8 grid of 750x500 tiles, tile k (row-major) the centre crop of
photograph kodim(k mod 24 + 1), a portrait photograph turned 90 degrees anticlockwise first, so no tile is resampled.
Pillow encodes it baseline at quality 90 with 4:2:0 chroma and the Display P3 profile embedded (no EXIF), so the
row's colour step converts. Replaces <out>/images with the file and writes <out>/source.json: the photographs' origin
and licence, the encoder, and the file's derivedFrom, profile, size and SHA-256. Pillow's libjpeg-turbo decides the
bytes, so the run refuses any Pillow but the version source.json records. The defaults are the committed
tests/assets/verification/benchmark/png/images, conformance/icc/cases/profiles/builtin-display-p3.icc and
tests/assets/verification/benchmark/serve.
"""

import argparse
import hashlib
import json
import os
import shutil
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
VERIFICATION = os.path.join(ROOT, "tests", "assets", "verification")
PILLOW = "12.3.0"
NAME = "mosaic-6000x4000.jpg"
COLUMNS, ROWS, TILE_WIDTH, TILE_HEIGHT = 8, 8, 750, 500
QUALITY = 90
LFS_VERSION = b"version https://git-lfs.github.com/spec/v1"


def sha256(path):
    with open(path, "rb") as f:
        return hashlib.sha256(f.read()).hexdigest()


def build(png_dir, profile_path, out):
    from PIL import Image
    import PIL

    if PIL.__version__ != PILLOW:
        raise SystemExit(f"serve_corpus.py needs Pillow {PILLOW}, not {PIL.__version__}")
    names = [f"kodim{n:02d}.png" for n in range(1, 25)]
    for name in names:
        with open(os.path.join(png_dir, name), "rb") as f:
            if f.read(len(LFS_VERSION)) == LFS_VERSION:
                raise SystemExit(f"{name} is an LFS pointer: git lfs pull --include 'tests/assets/verification/benchmark/png/**'")
    with open(profile_path, "rb") as f:
        profile = f.read()
    mosaic = Image.new("RGB", (COLUMNS * TILE_WIDTH, ROWS * TILE_HEIGHT))
    for k in range(COLUMNS * ROWS):
        with Image.open(os.path.join(png_dir, names[k % len(names)])) as photo:
            photo = photo.convert("RGB")
            if photo.height > photo.width:
                photo = photo.transpose(Image.Transpose.ROTATE_90)
            left, top = (photo.width - TILE_WIDTH) // 2, (photo.height - TILE_HEIGHT) // 2
            tile = photo.crop((left, top, left + TILE_WIDTH, top + TILE_HEIGHT))
        mosaic.paste(tile, ((k % COLUMNS) * TILE_WIDTH, (k // COLUMNS) * TILE_HEIGHT))

    images = os.path.join(out, "images")
    if os.path.isdir(images):
        shutil.rmtree(images)
    os.makedirs(images)
    path = os.path.join(images, NAME)
    mosaic.save(path, "JPEG", quality=QUALITY, subsampling=2, progressive=False, optimize=False, icc_profile=profile)
    profile_name = os.path.relpath(profile_path, VERIFICATION).replace(os.sep, "/")
    source = {
        "schemaVersion": 1,
        "generator": "tools/benchmarks/serve_corpus.py",
        "origin": "Kodak Lossless True Color Image Suite (the benchmark.png photographs)",
        "licence": "released by the Eastman Kodak Company for unrestricted usage",
        "encoder": f"Pillow {PILLOW}: baseline JPEG, quality {QUALITY}, 4:2:0, the profile embedded as ICC_PROFILE, no EXIF",
        "files": [
            {
                "name": NAME,
                "width": COLUMNS * TILE_WIDTH,
                "height": ROWS * TILE_HEIGHT,
                "derivedFrom": [f"benchmark/png/images/{name}" for name in names],
                "layout": f"{COLUMNS}x{ROWS} tiles of {TILE_WIDTH}x{TILE_HEIGHT}, tile k the centre crop of photograph "
                          "k mod 24, a portrait photograph turned 90 degrees anticlockwise first",
                "profile": profile_name,
                "profileSha256": hashlib.sha256(profile).hexdigest(),
                "size": os.path.getsize(path),
                "sha256": sha256(path),
            }
        ],
    }
    with open(os.path.join(out, "source.json"), "w", encoding="utf-8") as f:
        json.dump(source, f, indent=2)
        f.write("\n")
    return path


def main(argv):
    parser = argparse.ArgumentParser(prog="serve_corpus.py")
    parser.add_argument("--png-dir", default=os.path.join(VERIFICATION, "benchmark", "png", "images"))
    parser.add_argument("--profile", default=os.path.join(VERIFICATION, "conformance", "icc", "cases", "profiles",
                                                          "builtin-display-p3.icc"))
    parser.add_argument("--out", default=os.path.join(VERIFICATION, "benchmark", "serve"))
    args = parser.parse_args(argv)
    print(build(args.png_dir, args.profile, args.out))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
