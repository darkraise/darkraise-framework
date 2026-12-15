#!/usr/bin/env python3
"""Gate 13: a scenes=true dispatch at the pushed branch stays within every scene ceiling, with one rerun when over.

scene_budgets.py [--repo <path>]   (the environment passes through: CI_DISPATCH_BRANCH as tools/ci-dispatch.sh reads it)
Exit 0 within (first run or rerun), 1 over twice or killed by a signal (under Git Bash a signal shows as exit
signal << 8, passed through), 2 when Windows has no Git Bash to start the dispatch with, else the dispatch's own
failing exit code. On Windows the script runs under Git for Windows' bin/bash.exe, found from `git --exec-path`: never
the first bash on PATH, which can be the WSL launcher System32\\bash.exe.
"""

import argparse
import os
import re
import subprocess
import sys
from pathlib import Path

OVER = re.compile(r"budget: over [0-9]+")
STEPS = ["--expect-step", "Fixed scenes", "--expect-step", "Scene budgets", "scenes=true"]


def say(line):
    print(line, flush=True)


def git_bash(exec_path):
    """Git for Windows' bin/bash.exe for the git whose `git --exec-path` is exec_path (<root>/<env>/libexec/git-core),
    or None. bin/bash.exe, not usr/bin/bash.exe, because it puts git's own tools on PATH."""
    parents = Path(exec_path).parents
    if len(parents) < 3:
        return None
    bash = parents[2] / "bin" / "bash.exe"
    return bash if bash.is_file() else None


def windows_bash():
    try:
        found = subprocess.run(["git", "--exec-path"], capture_output=True, text=True, check=True)
    except (OSError, subprocess.CalledProcessError):
        return None
    return git_bash(found.stdout.strip())


def dispatch_command(repo, windows, find_bash=windows_bash):
    """The argv that starts tools/ci-dispatch.sh, or None when Windows has no Git Bash."""
    script = repo / "tools" / "ci-dispatch.sh"
    if not windows:
        return [str(script), *STEPS]
    bash = find_bash()
    return None if bash is None else [str(bash), script.as_posix(), *STEPS]


def dispatch(repo, command):
    """Runs tools/ci-dispatch.sh, echoing its stdout as it arrives; returns (exit code, whether an over line came)."""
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
    command = dispatch_command(repo, os.name == "nt")
    if command is None:
        say("scene budgets: no Git for Windows bash (bin/bash.exe from `git --exec-path`) to start tools/ci-dispatch.sh")
        return 2
    rc, over = dispatch(repo, command)
    if rc == 0:
        say("scene budgets: within")
        return 0
    if rc != 1 or not over:
        return failed(rc)
    say("scene budgets: over on the first run, dispatching once more")
    rc, over = dispatch(repo, command)
    if rc == 0:
        say("scene budgets: within on the rerun (first run over)")
        return 0
    if rc == 1 and over:
        say("scene budgets: over twice")
        return 1
    return failed(rc)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
