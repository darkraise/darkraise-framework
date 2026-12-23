#!/usr/bin/env python3
"""Fetches the benchmark.raw corpus of the raw.dng-ahd row: the camera files benchmark/raw/source.json pins.

    raw_corpus.py [--out ROOT]    ROOT holds benchmark/raw/source.json (default: tests/assets/verification)
"""

import argparse
import json
import os
import shutil
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.join(ROOT, "tools", "conformance"))

import generate  # noqa: E402


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--out", default=os.path.join(ROOT, "tests", "assets", "verification"), metavar="ROOT")
    corpus = os.path.join(parser.parse_args().out, "benchmark", "raw")
    with open(os.path.join(corpus, "source.json"), encoding="utf-8") as f:
        files = json.load(f)["files"]
    images = os.path.join(corpus, "images")
    shutil.rmtree(images, ignore_errors=True)
    os.makedirs(images)
    for entry in files:
        shutil.copyfile(generate.fetch(entry), os.path.join(images, entry["name"]))
    print(f"raw_corpus: {len(files)} files in {images}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
