"""gitbash_tests.py MODULE...: unittest on this Windows PC with Git's bash in place of WSL's, for tests that start bash and the fake gh.
Run it from the repository root with a Python that has a python3.exe beside it, first on the PATH."""
import os, subprocess, sys, unittest
sys.path[:0] = [os.path.abspath("tools/tests")]
run = subprocess.run
BASH = r"C:\Program Files\Git\usr\bin\bash.exe"
BASH = next(p for p in (BASH, r"C:\Program Files\Git\bin\bash.exe") if os.path.exists(p))
def patched(args, *a, **k):
    if isinstance(args, list) and args[0] == "bash": args = [BASH, *args[1:]]
    if k.get("text"): k.setdefault("encoding", "utf-8")
    return run(args, *a, **k)
subprocess.run = patched
unittest.main(module=None, argv=["x", *sys.argv[1:]])
