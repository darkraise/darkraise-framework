#!/usr/bin/env python3
"""Gate 3: no conformance case carries a pending mark in a format the change touches.

conformance_pending.py [--base <sha> | --all] [--repo <path>]   (GATES_BASE=<sha|all> when neither flag is given)
Exit 0 when no touched format has a pending case, 1 when one does, 2 on a bad manifest or an unmapped format.
"""

import argparse
import json
import os
import subprocess
import sys
from pathlib import Path

CONFORMANCE = "tests/assets/verification/conformance"
CODECS = "src/Darkraise/Imaging/Codecs"


class GateError(Exception):
    pass


def git(repo, *args):
    result = subprocess.run(["git", "-C", str(repo), *args], capture_output=True, text=True, timeout=120)
    if result.returncode != 0:
        raise GateError(f"git {' '.join(args)} failed: {result.stderr.strip()}")
    return result.stdout


def formats(repo):
    root = repo / CONFORMANCE
    found = sorted(d.name for d in root.iterdir() if (d / "manifest.json").is_file()) if root.is_dir() else []
    folders = {}
    if (repo / CODECS).is_dir():
        folders = {d.name.replace("-", "").lower(): d.name for d in (repo / CODECS).iterdir() if d.is_dir()}
    return {fmt: codec_folder(fmt, folders) for fmt in found}


def codec_folder(fmt, folders):
    # The folder of the directory's own name wins, so a jpeg-xl directory beside a JpegXl folder is not JPEG's; else
    # the part before the first hyphen (jpeg-full is JPEG's). Names compare case-insensitively without hyphens.
    own = fmt.replace("-", "").lower()
    if own in folders:
        return folders[own]
    prefix = fmt.split("-", 1)[0].lower()
    if "-" in fmt and prefix in folders:
        return folders[prefix]
    if "-" in fmt:
        raise GateError(f"format {fmt} has no folder named {own} or {prefix} under {CODECS}/")
    raise GateError(f"format {fmt} has no folder of that name under {CODECS}/")


def pending_cases(repo, fmt):
    path = f"{CONFORMANCE}/{fmt}/manifest.json"
    try:
        with open(repo / path, encoding="utf-8") as handle:
            manifest = json.load(handle)
    except json.JSONDecodeError as error:
        raise GateError(f"{path} is not valid JSON: {error}") from error
    return [(case["id"], case["pending"]) for case in manifest.get("cases", []) if case.get("pending")]


def changed_paths(repo, base):
    paths = set(git(repo, "diff", "--name-only", base, "HEAD").splitlines())
    entries = git(repo, "status", "--porcelain", "-z", "--untracked-files=all").split("\0")
    i = 0
    while i < len(entries):
        entry = entries[i]
        if entry:
            paths.add(entry[3:])
            if entry[0] in "RC":
                i += 1
                paths.add(entries[i])
        i += 1
    return {p for p in paths if p}


def touched(fmt, folder, paths):
    prefixes = (f"{CONFORMANCE}/{fmt}/".lower(), f"{CODECS}/{folder}/".lower())
    return any(p.lower().startswith(prefixes) for p in paths)


def main(argv):
    parser = argparse.ArgumentParser(prog="conformance_pending.py")
    choice = parser.add_mutually_exclusive_group()
    choice.add_argument("--base")
    choice.add_argument("--all", action="store_true")
    parser.add_argument("--repo", default=".")
    args = parser.parse_args(argv)
    repo = Path(args.repo).resolve()
    try:
        every = formats(repo)
        cases = {fmt: pending_cases(repo, fmt) for fmt in every}
        base = args.base or (None if args.all else os.environ.get("GATES_BASE") or None)
        if args.all or base == "all":
            checked = list(every)
        elif base:
            paths = changed_paths(repo, base)
            checked = [fmt for fmt in every if touched(fmt, every[fmt], paths)]
        else:
            base = git(repo, "merge-base", "master", "HEAD").strip()
            # An empty change set (HEAD is master) must not pass unchecked, so it checks every format.
            if base == git(repo, "rev-parse", "HEAD").strip():
                checked = list(every)
            else:
                paths = changed_paths(repo, base)
                checked = [fmt for fmt in every if touched(fmt, every[fmt], paths)]
    except GateError as error:
        print(f"conformance_pending: {error}", file=sys.stderr)
        return 2
    listed = [f"{fmt}/{case_id}: {pending}" for fmt in checked for case_id, pending in cases[fmt]]
    if listed:
        print("\n".join(listed))
        return 1
    print(f"conformance pending: none ({', '.join(checked) if checked else 'no format touched'})")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
