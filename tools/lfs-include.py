#!/usr/bin/env python3
"""Prints the comma-joined path globs of the register's LFS assets in the given gates, for git lfs pull --include.
--all adds the generated assets, whose globs fetch only the LFS files committed under them.

lfs-include.py [--register <path>] (--gate <g>)... | --all | (--asset <id>)...
"""

import argparse
import json
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PREFIX = "tests/assets/verification/"


def lfs_globs(register, gates):
    """The path globs, relative to tests/assets/verification, of the register's LFS assets in the given gates."""
    with open(register, encoding="utf-8") as f:
        assets = json.load(f)["assets"]
    return [a["pathGlob"] for a in assets if a["gate"] in gates and a["storage"] == "lfs"]


def main(argv):
    parser = argparse.ArgumentParser(prog="lfs-include.py")
    parser.add_argument("--register", default=os.path.join(ROOT, PREFIX, "register.json"))
    selection = parser.add_mutually_exclusive_group(required=True)
    selection.add_argument("--gate", action="append", choices=["commit", "nightly", "milestone"])
    selection.add_argument("--all", action="store_true")
    selection.add_argument("--asset", action="append")
    args = parser.parse_args(argv)

    if args.gate:
        print(",".join(PREFIX + glob for glob in lfs_globs(args.register, args.gate)))
        return 0
    with open(args.register, encoding="utf-8") as f:
        assets = json.load(f)["assets"]
    if args.asset:
        known = {a["id"] for a in assets}
        for asset_id in args.asset:
            if asset_id not in known:
                print(f"unknown asset {asset_id}", file=sys.stderr)
                return 2
        chosen = [a for a in assets if a["id"] in args.asset]
        storages = ("lfs",)
    else:
        chosen = assets
        # A generated corpus can commit LFS files beside what it rebuilds (metadata-raw's references/).
        storages = ("lfs", "generated")
    globs = [PREFIX + a["pathGlob"] for a in chosen if a["storage"] in storages]
    print(",".join(globs))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
