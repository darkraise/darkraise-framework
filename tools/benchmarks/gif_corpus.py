#!/usr/bin/env python3
"""Builds the benchmark.gif corpus of the GIF codec spec (Decision 13) from the benchmark.png photographs.

gif_corpus.py [--png-dir DIR] [--out DIR] [--host COMMAND]

Builds gif-encode-host (through generate.py's host builder) unless --host gives a command that runs a built one, runs
`benchmark <png-dir> <work>`, then replaces <out>/images with its files and writes <out>/source.json: the photographs'
origin and licence, the encoder settings, and each file's derivedFrom, frames, size and SHA-256. The defaults are the
committed tests/assets/verification/benchmark/png/images and tests/assets/verification/benchmark/gif.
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

ENCODER = "Wu, 256 colours, no dither"
LFS_VERSION = b"version https://git-lfs.github.com/spec/v1"
PAN = ("each frame a 384x384 window moving diagonally across the centre 512x512 crop of the photograph, the crop first "
       "reduced to 256 colours (Wu, no dither, written as a still GIF and decoded back); 8 frames of 100 ms, looping")
SPRITE = ("a 16x16 sprite of 8 colours crossing a 192x128 background of seeded 8x8 tiles with a transparent 64x64 hole; "
          "60 frames of 40 ms, looping; sub-region frames with disposal 1, clearing frames with disposal 2")


def sha256(path):
    with open(path, "rb") as f:
        return hashlib.sha256(f.read()).hexdigest()


def source_json(png_source, listed, images):
    """The corpus's source.json from benchmark/png's source.json, the host's listing and the written images."""
    files = []
    for entry in sorted(listed, key=lambda e: e["name"]):
        path = os.path.join(images, entry["name"])
        record = {"name": entry["name"],
                  "derivedFrom": entry["derivedFrom"] if entry["derivedFrom"] == "generated"
                  else f"benchmark/png/images/{entry['derivedFrom']}",
                  "encoder": ENCODER, "frames": entry["frames"]}
        if entry["name"].startswith("pan-"):
            record["description"] = PAN
        elif entry["derivedFrom"] == "generated":
            record["description"] = SPRITE
            record["disposals"] = entry["disposals"]
        record["size"] = os.path.getsize(path)
        record["sha256"] = sha256(path)
        files.append(record)
    return {"schemaVersion": 1,
            "origin": f"{png_source['origin']} (the benchmark.png photographs), and one generated sprite animation",
            "licence": png_source["licence"],
            "licenceSource": png_source["licenceSource"],
            "encoder": f"Darkraise GifCodec through gif-encode-host benchmark: GifEncoderOptions {{ Quantizer = Wu, "
                       f"MaxColors = 256, Dither = None, Palette = Local }} ({ENCODER})",
            "files": files}


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--png-dir", default=os.path.join(BENCHMARK, "png", "images"))
    parser.add_argument("--out", default=os.path.join(BENCHMARK, "gif"))
    parser.add_argument("--host", help="a command that runs a built gif-encode-host")
    args = parser.parse_args(argv)

    for name in sorted(os.listdir(args.png_dir)):
        with open(os.path.join(args.png_dir, name), "rb") as f:
            if f.read(len(LFS_VERSION)) == LFS_VERSION:
                print(f"gif_corpus.py: {name} is an LFS pointer; fetch benchmark/png first", file=sys.stderr)
                return 1
    with open(os.path.join(os.path.dirname(args.png_dir), "source.json"), encoding="utf-8") as f:
        png_source = json.load(f)

    work = tempfile.mkdtemp(prefix="gif-corpus-")
    try:
        host = shlex.split(args.host) if args.host else generate.encode_host(work, "gif-encode-host",
                                                                             generate.GIF_ENCODE_HOST)
        produced = os.path.join(work, "out")
        result = generate.run(host + ["benchmark", args.png_dir, produced], timeout=3000)
        listed = json.loads(result.stdout.strip().splitlines()[-1])
        images = os.path.join(args.out, "images")
        shutil.rmtree(images, ignore_errors=True)
        shutil.copytree(produced, images)
        corpus = source_json(png_source, listed, images)
        with open(os.path.join(args.out, "source.json"), "w", encoding="utf-8", newline="\n") as f:
            json.dump(corpus, f, indent=2)
            f.write("\n")
    except generate.GenerateError as error:
        print(f"gif_corpus.py: {error}", file=sys.stderr)
        return 1
    finally:
        shutil.rmtree(work, ignore_errors=True)
    print(f"gif_corpus.py: wrote {len(corpus['files'])} files to {images}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
