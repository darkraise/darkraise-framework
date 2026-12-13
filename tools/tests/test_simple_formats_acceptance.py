"""Checks on the simple formats acceptance file and test inventory
(docs/dforge/specs/2026-12-07-simple-formats-design.md): one fact per acceptance statement, skipped with its filling
task until that task lands, and an inventory of every test file that mentioned BMP, ICO, CUR, TGA, PNM or QOI at the
commit the epic's first code task started from."""

import os
import re
import subprocess
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SPEC = ROOT / "docs/dforge/specs/2026-12-07-simple-formats-design.md"
ACCEPTANCE = ROOT / "tests/Darkraise.Acceptance.Tests/Imaging/simple-formats.acceptance.cs"
INVENTORY = ROOT / "tests/Darkraise.Tests/Imaging/simple-formats.inventory.md"
INVENTORY_ROOTS = ("tests/Darkraise.Tests", "tests/Darkraise.Win32UI.Tests", "tests/Darkraise.AotTests")
INVENTORY_PATTERN = re.compile(
    r'Bmp[A-Z]\w*'
    r'|"(bmp|ico|cur|tga|pnm|qoi)"'
    r"|\.(bmp|dib|ico|cur|tga|pnm|pbm|pgm|ppm|pam|pfm|qoi)\b"
    r"|image/(bmp|x-icon|x-tga|qoi|vnd\.microsoft\.icon)"
)

# The task that fills each statement's fact; a statement several tasks fill names the last one.
FILLING_TASK = {
    1: 17, 2: 30, 3: 17, 4: 11, 5: 20, 6: 13, 7: 13, 8: 14, 9: 15, 10: 16, 11: 17, 12: 17, 13: 17, 14: 13, 15: 25,
    16: 26, 17: 17, 18: 20, 19: 21, 20: 23, 21: 25, 22: 25, 23: 25, 24: 17, 25: 30, 26: 27, 27: 22, 28: 28, 29: 29,
    30: 29, 31: 17, 32: 30, 33: 16, 34: 25, 35: 17, 36: 25, 37: 13, 38: 13,
}  # fmt: skip

FACT = re.compile(
    r"^    \[(?P<attribute>[^\]\n]*)\]\n    public (?:async Task|void) A(?P<number>\d+)_\w+\(\)(?P<rest>[^\n]*)", re.M
)
SKIP = re.compile(r'Skip = "([^"]*)"')


def statements():
    text = SPEC.read_text(encoding="utf-8")
    section = text.split("\n## Acceptance\n", 1)[1].split("\n## ", 1)[0]
    return [int(n) for n in re.findall(r"^A(\d+)\. ", section, re.M)]


def git(*arguments, data=None):
    return subprocess.run(["git", *arguments], cwd=ROOT, capture_output=True, input=data, timeout=300)


def blobs(commit, paths):
    """The content of each path at the commit, read from git's object store in one process."""
    request = "".join(f"{commit}:{path}\n" for path in paths).encode()
    out = git("cat-file", "--batch", data=request).stdout
    contents, position = {}, 0
    for path in paths:
        end = out.index(b"\n", position)
        size = int(out[position:end].split()[2])
        contents[path] = out[end + 1 : end + 1 + size]
        position = end + 1 + size + 1
    return contents


class Acceptance(unittest.TestCase):
    def test_one_fact_per_statement(self):
        numbers = statements()
        self.assertEqual(list(range(1, len(numbers) + 1)), numbers)
        self.assertEqual(sorted(FILLING_TASK), numbers, "FILLING_TASK does not name every statement of the spec")
        self.assertTrue(ACCEPTANCE.is_file(), f"{ACCEPTANCE} does not exist")
        text = ACCEPTANCE.read_text(encoding="utf-8")
        self.assertIn("public sealed class SimpleFormatsAcceptanceTests", text)
        self.assertIn("namespace Darkraise.Imaging.Tests;", text)

        methods = [int(n) for n in re.findall(r"\bA(\d+)_\w+\(", text)]
        facts = {int(m["number"]): m for m in FACT.finditer(text)}

        self.assertEqual(numbers, sorted(methods), "the file does not hold exactly one A<n>_ method per statement")
        for number in numbers:
            self.assertIn(number, facts, f"A{number} is not a public method under an attribute")
            fact = facts[number]
            self.assertRegex(fact["attribute"], r"^Fact\b", f"A{number} is not a [Fact]")
            skip = SKIP.search(fact["attribute"])
            expected = f"Task {FILLING_TASK[number]}"
            if re.fullmatch(r"\s*\{\s*\}\s*", fact["rest"]):
                self.assertIsNotNone(skip, f"A{number} has an empty body and no Skip")
            if skip:
                self.assertEqual(expected, skip[1], f"A{number}")

    def test_no_fact_is_skipped(self):
        text = ACCEPTANCE.read_text(encoding="utf-8")
        facts = list(FACT.finditer(text))
        self.assertEqual(len(statements()), len(facts))
        for fact in facts:
            self.assertIsNone(SKIP.search(fact["attribute"]), f"A{fact['number']} is skipped")
            self.assertIsNone(re.fullmatch(r"\s*\{\s*\}\s*", fact["rest"]), f"A{fact['number']} has an empty body")

    def test_inventory_lists_every_mentioning_test(self):
        self.assertTrue(INVENTORY.is_file(), f"{INVENTORY} does not exist")
        lines = INVENTORY.read_text(encoding="utf-8").split("\n")
        base = re.fullmatch(r"Base: ([0-9a-f]{40})", lines[0])
        self.assertIsNotNone(base, f"the inventory's first line is not `Base: <40-hex sha>`: {lines[0]!r}")
        commit = base[1]
        listing = git("ls-tree", "-r", "--name-only", commit, "--", *INVENTORY_ROOTS)
        if listing.returncode != 0:
            # CI clones full history, so a missing base commit there means the checkout changed, not a shallow clone.
            if os.environ.get("GITHUB_ACTIONS"):
                self.fail(f"{commit} is not in this checkout: {listing.stderr.decode().strip()}")
            self.skipTest(f"{commit} is not in this checkout")
        paths = listing.stdout.decode().splitlines()
        self.assertGreater(len(paths), 1000)
        mentioning = sorted(
            path
            for path, content in blobs(commit, paths).items()
            if INVENTORY_PATTERN.search(content.decode("utf-8", errors="replace"))
        )

        rows = [[cell.strip() for cell in line.strip("|").split("|")] for line in lines if line.startswith("| ")]
        self.assertEqual(["File", "What it asserts about these formats", "Changed by"], rows[0])
        entries = rows[1:]
        for entry in entries:
            self.assertEqual(3, len(entry), entry)
        listed = [entry[0].strip("`") for entry in entries]

        self.assertEqual(mentioning, sorted(listed))
        self.assertEqual(len(listed), len(set(listed)), "a file is listed twice")
        for path, what, changed_by in entries:
            self.assertTrue(what, f"{path} has no description")
            task = re.fullmatch(r"Task (\d+)", changed_by)
            if changed_by != "none":
                self.assertIsNotNone(task, f"{path}: `{changed_by}` is neither `none` nor `Task <k>`")
                self.assertTrue(8 <= int(task[1]) <= 30, f"{path}: {changed_by}")


if __name__ == "__main__":
    unittest.main()
