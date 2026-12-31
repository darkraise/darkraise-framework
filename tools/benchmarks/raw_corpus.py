#!/usr/bin/env python3
"""Fetches the corpora of the raw rows, the camera files their source.json pins: benchmark.raw of raw.dng-ahd, and
benchmark.raw-vendor of raw.cr3, raw.raf and raw.nef.

    raw_corpus.py [--out ROOT] [NAME ...]    raw or raw-vendor, both by default; other names are left alone. ROOT holds
                                             benchmark/<name>/source.json (default: tests/assets/verification)
"""

import argparse
import json
import os
import shutil
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.join(ROOT, "tools", "conformance"))

import generate  # noqa: E402

CORPORA = ["raw", "raw-vendor"]


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--out", default=os.path.join(ROOT, "tests", "assets", "verification"), metavar="ROOT")
    parser.add_argument("names", nargs="*", default=CORPORA, metavar="NAME")
    args = parser.parse_args()
    for name in CORPORA:
        if name in args.names:
            fetch(os.path.join(args.out, "benchmark", name))
    return 0


def fetch(corpus):
    with open(os.path.join(corpus, "source.json"), encoding="utf-8") as f:
        files = json.load(f)["files"]
    images = os.path.join(corpus, "images")
    shutil.rmtree(images, ignore_errors=True)
    os.makedirs(images)
    for entry in files:
        shutil.copyfile(generate.fetch(entry), os.path.join(images, entry["name"]))
    print(f"raw_corpus: {len(files)} files in {images}")


if __name__ == "__main__":
    sys.exit(main())
