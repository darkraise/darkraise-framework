#!/usr/bin/env python3
"""Gate 13: a scenes=true dispatch at the pushed branch stays within every scene ceiling, with one rerun when over.

scene_budgets.py [--repo <path>]   (the environment passes through: CI_DISPATCH_BRANCH as tools/ci-dispatch.sh reads it)
Exit 0 within (first run or rerun), 1 over twice or killed by a signal, else the dispatch's own failing exit code.
"""

import argparse
import re
import subprocess
import sys
from pathlib import Path

OVER = re.compile(r"budget: over [0-9]+")
STEPS = ["--expect-step", "Fixed scenes", "--expect-step", "Scene budgets", "scenes=true"]


def say(line):
    print(line, flush=True)


def dispatch(repo):
    """Runs tools/ci-dispatch.sh, echoing its stdout as it arrives; returns (exit code, whether an over line came)."""
    command = [str(repo / "tools" / "ci-dispatch.sh"), *STEPS]
    # A runner log may hold bytes that are not UTF-8; a decoding error must not pass for a dispatch verdict.
    process = subprocess.Popen(
        command, cwd=repo, stdout=subprocess.PIPE, text=True, encoding="utf-8", errors="replace"
    )
    over = False
    try:
        for line in process.stdout:
            sys.stdout.write(line)
            sys.stdout.flush()
            over = over or bool(OVER.search(line))
        process.stdout.close()
        return process.wait(), over
    finally:
        if process.poll() is None:
            process.kill()
            process.wait()


def failed(rc):
    say(f"scene budgets: dispatch failed (exit {rc})")
    return rc if rc > 0 else 1


def main(argv):
    parser = argparse.ArgumentParser(prog="scene_budgets.py")
    parser.add_argument("--repo", default=".")
    args = parser.parse_args(argv)
    repo = Path(args.repo).resolve()
    rc, over = dispatch(repo)
    if rc == 0:
        say("scene budgets: within")
        return 0
    if rc != 1 or not over:
        return failed(rc)
    say("scene budgets: over on the first run, dispatching once more")
    rc, over = dispatch(repo)
    if rc == 0:
        say("scene budgets: within on the rerun (first run over)")
        return 0
    if rc == 1 and over:
        say("scene budgets: over twice")
        return 1
    return failed(rc)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
