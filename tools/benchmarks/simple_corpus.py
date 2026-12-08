#!/usr/bin/env python3
"""Builds the benchmark.simple corpus of the simple formats spec (section 8) from the benchmark.png photographs.

simple_corpus.py [--png-dir DIR] [--out DIR] [--host COMMAND]

Builds simple-encode-host (through generate.py's host builder) unless --host gives a command that runs a built one,
runs `benchmark <png-dir> <work>`, then replaces <out>/images with its files and writes <out>/source.json: the
photographs' origin and licence, the encoder settings, and each file's derivedFrom, format, size and SHA-256. The
defaults are the committed tests/assets/verification/benchmark/png/images and tests/assets/verification/benchmark/simple.
"""

import argparse
import hashlib
import json
import os
import shlex
import shutil
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
BENCHMARK = os.path.join(ROOT, "tests", "assets", "verification", "benchmark")
sys.path.insert(0, os.path.join(ROOT, "tools", "conformance"))
import generate  # noqa: E402

LFS_VERSION = b"version https://git-lfs.github.com/spec/v1"
# The settings simple-encode-host benchmark writes each format with, by codec id.
ENCODERS = {
    "bmp": "BmpEncoderOptions { Depth = Rgb24 } (24-bit BMP)",
    "tga": "TgaEncoderOptions { Kind = TrueColor24, Rle = true, BottomUp = false } (24-bit run-length TGA, top-left "
           "origin)",
    "pnm": "PnmEncoderOptions { Format = Ppm, Plain = false } (raw P6)",
    "qoi": "QoiEncoderOptions { LinearColorspace = false } on an Rgb8 frame (3-channel sRGB QOI)",
}


def sha256(path):
    with open(path, "rb") as f:
        return hashlib.sha256(f.read()).hexdigest()


def source_json(png_source, listed, images):
    """The corpus's source.json from benchmark/png's source.json, the host's listing and the written images."""
    files = []
    for entry in sorted(listed, key=lambda e: e["name"]):
        path = os.path.join(images, entry["name"])
        files.append({"name": entry["name"], "derivedFrom": f"benchmark/png/images/{entry['derivedFrom']}",
                      "format": entry["format"], "size": os.path.getsize(path), "sha256": sha256(path)})
    return {"schemaVersion": 1,
            "origin": f"{png_source['origin']} (the benchmark.png photographs), each written in four formats",
            "licence": png_source["licence"],
            "licenceSource": png_source["licenceSource"],
            "encoder": "Darkraise BmpCodec, TgaCodec, PnmCodec and QoiCodec through simple-encode-host benchmark",
            "encoders": ENCODERS,
            "files": files}


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--png-dir", default=os.path.join(BENCHMARK, "png", "images"))
    parser.add_argument("--out", default=os.path.join(BENCHMARK, "simple"))
    parser.add_argument("--host", help="a command that runs a built simple-encode-host")
    args = parser.parse_args(argv)

    for name in sorted(os.listdir(args.png_dir)):
        with open(os.path.join(args.png_dir, name), "rb") as f:
            if f.read(len(LFS_VERSION)) == LFS_VERSION:
                print(f"simple_corpus.py: {name} is an LFS pointer; fetch benchmark/png first", file=sys.stderr)
                return 1
    with open(os.path.join(os.path.dirname(args.png_dir), "source.json"), encoding="utf-8") as f:
        png_source = json.load(f)

    work = tempfile.mkdtemp(prefix="simple-corpus-")
    try:
        host = shlex.split(args.host) if args.host else generate.encode_host(work, "simple-encode-host",
                                                                             generate.SIMPLE_ENCODE_HOST)
        produced = os.path.join(work, "out")
        result = generate.run(host + ["benchmark", args.png_dir, produced], timeout=3000)
        listed = json.loads(result.stdout.strip().splitlines()[-1])
        images = os.path.join(args.out, "images")
        shutil.rmtree(images, ignore_errors=True)
        os.makedirs(args.out, exist_ok=True)
        shutil.copytree(produced, images)
        corpus = source_json(png_source, listed, images)
        with open(os.path.join(args.out, "source.json"), "w", encoding="utf-8", newline="\n") as f:
            json.dump(corpus, f, indent=2)
            f.write("\n")
    except generate.GenerateError as error:
        print(f"simple_corpus.py: {error}", file=sys.stderr)
        return 1
    finally:
        shutil.rmtree(work, ignore_errors=True)
    print(f"simple_corpus.py: wrote {len(corpus['files'])} files to {images}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
