"""Gate 4's fuzz_floor.py on Windows, where tools/fuzz/run.py cannot stop a process group (no SIGKILL, no killpg).

Only the way git is asked differs: the objects of HEAD are listed once, not one process for each path. The gate's own code reads the
ledgers and judges. Run it from the repository's root.
"""

import pathlib
import subprocess
import sys

sys.path.insert(0, str(pathlib.Path("tools/gates").resolve()))
import fuzz_floor  # noqa: E402

load, ask = fuzz_floor.load_run, fuzz_floor.git
listed = subprocess.run(["git", "ls-tree", "-r", "-t", "-z", "HEAD"], capture_output=True, check=True, timeout=60).stdout.decode()
OBJECTS = {entry.split("\t", 1)[1]: entry.split("\t", 1)[0].split()[2] for entry in listed.split("\0") if entry}


def gate_git(repo, *args):
    if args[:2] == ("cat-file", "-e"):
        path = args[2].removeprefix("HEAD:").rstrip("/")
        return subprocess.CompletedProcess(args, 0 if path in OBJECTS else 1, "", "")
    return ask(repo, *args)


def run_git(repo, *args):
    if args[0] != "rev-parse":
        raise SystemExit(f"unexpected: git {args}")
    return OBJECTS[args[1].removeprefix("HEAD:").rstrip("/")]


def load_run():
    run = load()
    run.git = run_git
    return run


fuzz_floor.load_run, fuzz_floor.git = load_run, gate_git
sys.exit(fuzz_floor.main(sys.argv[1:]))
