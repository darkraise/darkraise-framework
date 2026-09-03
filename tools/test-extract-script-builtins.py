#!/usr/bin/env python3
"""Golden test for extract-script-builtins.py.

Runs the extractor over the checked-in fixture slices in tools/fixtures and compares the
generated text with tools/fixtures/expected-ScriptBuiltins.Generated.cs.txt.

Usage:
    python tools/test-extract-script-builtins.py
"""

import difflib
import os
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
FIXTURES = os.path.join(HERE, "fixtures")
EXPECTED = os.path.join(FIXTURES, "expected-ScriptBuiltins.Generated.cs.txt")


def main():
    with tempfile.TemporaryDirectory() as work:
        actual_path = os.path.join(work, "actual.cs")
        command = [
            sys.executable,
            os.path.join(HERE, "extract-script-builtins.py"),
            os.path.join(FIXTURES, "aScriptFun-slice.pas"),
            actual_path,
            "--list",
            os.path.join(FIXTURES, "script-functions-list-slice.txt"),
            "--cfg",
            os.path.join(FIXTURES, "cfg-slice.txt"),
            "--translations",
            os.path.join(FIXTURES, "script-builtin-translations.json"),
        ]
        result = subprocess.run(command, capture_output=True, text=True, encoding="utf-8")
        if result.returncode != 0:
            sys.stderr.write(result.stdout + result.stderr)
            print("FAIL: the extractor exited %d" % result.returncode)
            return 1
        with open(actual_path, encoding="utf-8") as handle:
            actual = handle.read()

    with open(EXPECTED, encoding="utf-8") as handle:
        expected = handle.read()

    if actual == expected:
        print("PASS: the fixture run matches the golden output")
        return 0

    diff = difflib.unified_diff(
        expected.splitlines(), actual.splitlines(), fromfile="expected", tofile="actual", lineterm=""
    )
    print("\n".join(diff))
    print("FAIL: the fixture run does not match the golden output")
    return 1


if __name__ == "__main__":
    sys.exit(main())
