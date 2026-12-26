"""The seeds of the makers' raw targets: the cuts of conformance/raw-vendor-*, each packed into one file.

    python3 tools/fuzz/raw_vendor_seeds.py --target raw-canon --out DIR   write the target's seeds into DIR
    python3 tools/fuzz/raw_vendor_seeds.py --target raw-canon --assets    print the register's ids of its corpora, for
                                                                          tools/lfs-include.py
    python3 tools/fuzz/raw_vendor_seeds.py --list                         print the targets

A seed is `KEPT`, the length of the camera's file, the number of its ranges in 16 bits, each range's offset and length, all
little-endian, and the ranges' bytes: the form RawVendorTargets.cs reads."""

import argparse
import json
import os
import struct
import sys

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
CORPORA = os.path.join(REPO, "tests", "assets", "verification", "conformance")
# The parts of a target and, of `libraw`, which holds the later compressions of several makers, the extensions.
TARGETS = {
    "raw-canon": (("canon", None),),
    "raw-crx": (("crx", None), ("libraw", (".cr3",))),
    "raw-nikon-sony": (("nikon-sony", None), ("libraw", (".nef",))),
    "raw-fujifilm": (("fujifilm", None), ("libraw", (".raf",))),
    "raw-compact": (("compact", None), ("libraw", (".rw2", ".orf"))),
    "raw-medium": (("medium", None), ("libraw", (".iiq",))),
    "raw-vc5": (("gopro", None),),
    "raw-legacy": (("legacy", None),),
    "raw-x3f": (("sigma", None),),
}


def pack(length, ranges, kept):
    head = b"KEPT" + struct.pack("<IH", length, len(ranges))
    return head + b"".join(struct.pack("<II", offset, size) for offset, size in ranges) + kept


def seeds(target, corpora=CORPORA):
    """(name, bytes) of each seed."""
    for part, extensions in TARGETS[target]:
        folder = os.path.join(corpora, f"raw-vendor-{part}")
        with open(os.path.join(folder, "cases.json"), encoding="utf-8") as f:
            cases = json.load(f)["cases"]
        for case in cases:
            if extensions is not None and case["extension"] not in extensions:
                continue
            with open(os.path.join(folder, case["file"]), "rb") as f:
                kept = f.read()
            if len(kept) != sum(size for _, size in case["ranges"]):
                raise SystemExit(f"{case['file']} does not hold its ranges; is it an LFS pointer?")
            yield case["id"], pack(case["length"], case["ranges"], kept)


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--target", choices=sorted(TARGETS))
    parser.add_argument("--out", metavar="DIR")
    parser.add_argument("--assets", action="store_true")
    parser.add_argument("--list", action="store_true")
    args = parser.parse_args(argv)
    if args.list:
        print(*TARGETS, sep="\n")
        return 0
    if args.target is None or args.assets == (args.out is not None):
        parser.error("give --target with --out or --assets, or --list")
    if args.assets:
        print(*(f"conformance.raw-vendor-{part}" for part, _ in TARGETS[args.target]), sep="\n")
        return 0
    os.makedirs(args.out, exist_ok=True)
    for name, data in seeds(args.target):
        with open(os.path.join(args.out, name), "wb") as f:
            f.write(data)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
