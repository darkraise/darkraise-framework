#!/usr/bin/env python3
"""Prints the comma-joined path globs of the register's LFS assets in the given gates, for git lfs pull --include.

lfs-include.py [--register <path>] (--gate <g>)... | --all | (--asset <id>)...
"""

import argparse
import json
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PREFIX = "tests/assets/verification/"


def main(argv):
    parser = argparse.ArgumentParser(prog="lfs-include.py")
    parser.add_argument("--register", default=os.path.join(ROOT, PREFIX, "register.json"))
    selection = parser.add_mutually_exclusive_group(required=True)
    selection.add_argument("--gate", action="append", choices=["commit", "nightly", "milestone"])
    selection.add_argument("--all", action="store_true")
    selection.add_argument("--asset", action="append")
    args = parser.parse_args(argv)

    with open(args.register, encoding="utf-8") as f:
        assets = json.load(f)["assets"]
    if args.asset:
        known = {a["id"] for a in assets}
        for asset_id in args.asset:
            if asset_id not in known:
                print(f"unknown asset {asset_id}", file=sys.stderr)
                return 2
        chosen = [a for a in assets if a["id"] in args.asset]
    else:
        chosen = [a for a in assets if args.all or a["gate"] in args.gate]
    globs = [PREFIX + a["pathGlob"] for a in chosen if a["storage"] == "lfs"]
    print(",".join(globs))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
