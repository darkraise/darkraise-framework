#!/usr/bin/env python3
"""LibRaw's side of the raw rows: libraw_bench <operation> --warmup <w> --passes <p> --options {} <file>...

dng-ahd takes every file; decode.cr3, decode.raf and decode.nef take those with that extension.

Runs raw_reference, which tools/conformance/raw_build.py builds; the native's build line leaves its directory in
<this file>.dir. A pass is the sum over the files of what `raw_reference time` prints for one run: the unpacking and
dcraw_process with AHD, for an X-Trans sensor with its interpolation of three passes, without opening the file, in one
process and on one thread. The checksum is that of the interpolated pictures."""

import argparse
import hashlib
import json
import os
import re
import subprocess
import sys
import tempfile

METHOD = "ahd"
# The extension of an operation's files, or None for all of them.
OPERATIONS = {"dng-ahd": None, "decode.cr3": ".cr3", "decode.raf": ".raf", "decode.nef": ".nef"}
LINE = re.compile(rf" unpack ([0-9.]+) ms, {METHOD} ([0-9.]+) ms$")
TIMEOUT = 600


def reference(*arguments):
    with open(os.path.realpath(__file__) + ".dir", encoding="utf-8") as f:
        tool = os.path.join(f.read().strip(), "raw_reference")
    return subprocess.run([tool, *arguments], check=True, capture_output=True, text=True, timeout=TIMEOUT).stdout


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("operation", choices=list(OPERATIONS))
    parser.add_argument("--warmup", type=int, required=True)
    parser.add_argument("--passes", type=int, required=True)
    parser.add_argument("--options", required=True)
    parser.add_argument("files", nargs="+")
    args = parser.parse_args()
    if json.loads(args.options) != {}:
        parser.error("the operation takes no options")
    if args.warmup < 0 or args.passes < 1:
        parser.error("--warmup is at least 0 and --passes at least 1")
    extension = OPERATIONS[args.operation]
    files = [file for file in args.files if extension is None or file.lower().endswith(extension)]
    if not files:
        parser.error(f"{args.operation} was given no {extension} file")
    passes = [0.0] * args.passes
    checksum = hashlib.sha256()
    with tempfile.TemporaryDirectory() as work:
        picture = os.path.join(work, "picture")
        for file in files:
            runs = [LINE.search(line) for line in
                    reference("time", file, METHOD, str(args.warmup + args.passes)).splitlines()]
            if len(runs) != args.warmup + args.passes or not all(runs):
                raise SystemExit(f"libraw_bench: raw_reference timed {file} in another form")
            for i, run in enumerate(runs[args.warmup:]):
                passes[i] += float(run[1]) + float(run[2])
            reference("demosaic", file, METHOD, "shot", picture)
            with open(picture, "rb") as f:
                checksum.update(f.read())
    print(json.dumps({"row": f"libraw.{args.operation}", "side": "native", "passesMs": passes,
                      "checksum": checksum.hexdigest()[:16], "bytesOut": None, "library": "LibRaw 0.22.1", "zlib": None}))
    return 0


if __name__ == "__main__":
    sys.exit(main())
