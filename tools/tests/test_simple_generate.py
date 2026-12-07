import filecmp
import json
import os
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
CONFORMANCE = os.path.join(os.path.dirname(HERE), "conformance")

GROUPS = {
    "bmp": ("h12 h16 h40 h52 h56 h64 h108 h124 d1 d2 d4 d8 d16 d24 d32 rgb rle4 rle8 rle24 bitfields alphabitfields png "
            "jpeg topdown bottomup icc size-1x1 size-odd list-b-a list-b-b list-b-c list-b-d list-b-e list-b-f list-b-g "
            "list-b-h list-b-j list-b-k warn-truncated warn-corrupt-rle refuse").split(),
    "ico": ("ico cur bmp-d1 bmp-d4 bmp-d8 bmp-d24 bmp-d32 png set-16-32-48-256 list-i-a list-i-b list-i-c list-i-d "
            "list-i-e list-i-f list-i-g list-i-h warn-truncated warn-corrupt-entry refuse").split(),
}
LIST_ROWS = {"B": "abcdefghijk", "I": "abcdefgh"}
VERDICTS = ("as expected", "gap", "excluded", "owner")


def run_generator(fmt, out):
    script = os.path.join(CONFORMANCE, f"{fmt}_generate.py")
    result = subprocess.run([sys.executable, script, "--out", out], capture_output=True, text=True, timeout=240)
    if result.returncode != 0:
        raise AssertionError(f"{fmt}_generate.py failed: {result.stderr}")
    with open(os.path.join(out, "cases.json"), encoding="utf-8") as f:
        return json.load(f)


def trees_differ(first, second):
    """The relative paths that differ between two directory trees, files compared byte by byte."""
    comparison = filecmp.dircmp(first, second)
    differing = list(comparison.left_only) + list(comparison.right_only) + list(comparison.funny_files)
    _, mismatch, errors = filecmp.cmpfiles(first, second, comparison.common_files, shallow=False)
    differing += mismatch + errors
    for sub in comparison.common_dirs:
        differing += [f"{sub}/{name}" for name in trees_differ(os.path.join(first, sub), os.path.join(second, sub))]
    return differing


class GenerateTestsBase:
    fmt = None

    def generate_twice(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        first, second = os.path.join(work.name, "first"), os.path.join(work.name, "second")
        cases = run_generator(self.fmt, first)
        run_generator(self.fmt, second)
        self.assertEqual(trees_differ(first, second), [])
        return first, cases

    def check_covering(self, out, cases):
        ids = [case["id"] for case in cases]
        self.assertEqual(len(ids), len(set(ids)))
        covered = {group for case in cases for group in case["groups"]}
        self.assertEqual([group for group in GROUPS[self.fmt] if group not in covered], [])
        self.assertEqual(sorted(covered - set(GROUPS[self.fmt])), [])
        for case in cases:
            self.assertIn(case["outcome"], ("decode", "refuse"), case["id"])
            self.assertTrue(os.path.isfile(os.path.join(out, f"{case['id']}.{case['extension']}")), case["id"])
            self.assertEqual(case["pixelFormat"], "Bgra8", case["id"])
            if case["outcome"] == "decode" and not case["warnings"]:
                for name in self.expected_files(case):
                    self.assertTrue(os.path.isfile(os.path.join(out, "expected", name)), name)


class BmpGenerateTests(GenerateTestsBase, unittest.TestCase):
    fmt = "bmp"

    def expected_files(self, case):
        return [f"{case['id']}.pam"]

    def test_deterministic_and_covering(self):
        out, cases = self.generate_twice()
        self.check_covering(out, cases)


class IcoGenerateTests(GenerateTestsBase, unittest.TestCase):
    fmt = "ico"

    def expected_files(self, case):
        return [f"{case['id']}-{k}.pam" for k in range(len(case["frameSizes"]))]

    def test_deterministic_and_covering(self):
        out, cases = self.generate_twice()
        self.check_covering(out, cases)
        for case in cases:
            if case["outcome"] != "decode":
                continue
            # entries: directory order, each {"size": [w, h], "bits": n, "kept": bool}.
            kept = [(index, entry) for index, entry in enumerate(case["entries"]) if entry["kept"]]
            best_first = sorted(kept, key=lambda item: (-item[1]["size"][0] * item[1]["size"][1], -item[1]["bits"], item[0]))
            self.assertEqual(case["frameSizes"], [entry["size"] for _, entry in best_first], case["id"])
            self.assertTrue(case["frameSizes"], case["id"])


class ListTests(unittest.TestCase):
    def test_lists_b_and_i_are_recorded(self):
        with open(os.path.join(CONFORMANCE, "simple_lists.json"), encoding="utf-8") as f:
            rows = json.load(f)
        for name, letters in LIST_ROWS.items():
            self.assertEqual(sorted(row["row"] for row in rows if row["list"] == name), list(letters), name)
        for row in rows:
            label = f"{row['list']} ({row['row']})"
            for field in ("expected", "reference", "quote"):
                self.assertTrue(isinstance(row.get(field), str) and row[field].strip(), (label, field))
            self.assertIn(row.get("verdict"), VERDICTS, label)
            if row["verdict"] == "owner":
                self.assertTrue(isinstance(row.get("ruling"), str) and row["ruling"].strip(), label)
            else:
                self.assertNotIn("ruling", row, label)


if __name__ == "__main__":
    unittest.main()
