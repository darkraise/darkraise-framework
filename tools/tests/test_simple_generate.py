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
    "tga": ("type1 type2 type3 type9 type10 type11 d8 d15 d16 d24 d32 map15 map16 map24 map32 origin-bl origin-br "
            "origin-tl origin-tr list-t-a list-t-b list-t-c list-t-d list-t-e list-t-f list-t-g list-t-h warn-truncated "
            "warn-corrupt-rle refuse").split(),
    "pnm": ("p1 p2 p3 p4 p5 p6 p7 pf-color pf-gray maxval-1 maxval-15 maxval-255 maxval-1023 maxval-65535 pam-d1 pam-d2 "
            "pam-d3 pam-d4 list-n-a list-n-b list-n-c list-n-d list-n-e warn-truncated warn-corrupt-sample "
            "refuse").split(),
    "qoi": "rgb rgba op-rgb op-rgba op-index op-diff op-luma op-run list-q-a list-q-b list-q-c warn-truncated refuse".split(),
}
PIXEL_FORMATS = {
    "bmp": ("Bgra8",),
    "ico": ("Bgra8",),
    "tga": ("Bgra8", "Gray8", "GrayAlpha8"),
    "pnm": ("Gray8", "Gray16", "Rgb8", "Rgb16", "GrayAlpha8", "GrayAlpha16", "Rgba8", "Rgba16", "GrayFloat32",
            "RgbFloat32"),
    "qoi": ("Rgb8", "Rgba8"),
}
ROOT = os.path.dirname(os.path.dirname(HERE))
BMP_INPUTS = [
    "tests/assets/verification/conformance/png/cases/basn6a08.png",
    "tests/assets/verification/conformance/png/references/basn6a08.pam",
    "tests/assets/verification/conformance/jpeg/cases/synthetic-huff-base-444-q90.jpg",
    "tests/assets/verification/conformance/jpeg/references/synthetic-huff-base-444-q90.pam",
]
LFS_SKIP = 'LFS objects not fetched: git lfs pull --include "$(python3 tools/lfs-include.py --gate commit)"'


def is_lfs_pointer(path):
    with open(path, "rb") as handle:
        return handle.readline().rstrip(b"\r\n") == b"version https://git-lfs.github.com/spec/v1"


LIST_ROWS = {"B": "abcdefghijk", "I": "abcdefgh", "T": "abcdefgh", "N": "abcde", "Q": "abc"}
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
            self.assertIn(case["pixelFormat"], PIXEL_FORMATS[self.fmt], case["id"])
            if case["outcome"] == "decode" and not case["warnings"]:
                for name in self.expected_files(case):
                    self.assertTrue(os.path.isfile(os.path.join(out, "expected", name)), name)


class BmpGenerateTests(GenerateTestsBase, unittest.TestCase):
    fmt = "bmp"

    def expected_files(self, case):
        return [f"{case['id']}.pam"]

    def test_deterministic_and_covering(self):
        # The generator reads the inputs' content; their listing and presence are checked below either way.
        if any(is_lfs_pointer(os.path.join(ROOT, path)) for path in BMP_INPUTS):
            self.skipTest(LFS_SKIP)
        out, cases = self.generate_twice()
        self.check_covering(out, cases)

    def test_inputs_are_the_nested_payloads_of_the_other_corpora(self):
        # A references run fetches only what this lists beside the bmp corpus itself.
        script = os.path.join(CONFORMANCE, "bmp_generate.py")
        result = subprocess.run([sys.executable, script, "--inputs"], capture_output=True, text=True, timeout=60)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout.splitlines(), BMP_INPUTS)
        for path in BMP_INPUTS:
            self.assertTrue(os.path.isfile(os.path.join(ROOT, path)), path)

    def test_generate_relays_the_inputs(self):
        generate = os.path.join(CONFORMANCE, "generate.py")
        for fmt, expected in (("bmp", ",".join(BMP_INPUTS)), ("ico", ""), ("bmp-encode", ""), ("png", "")):
            result = subprocess.run([sys.executable, generate, fmt, "--inputs"], capture_output=True, text=True,
                                    timeout=60)
            self.assertEqual((result.returncode, result.stdout), (0, expected + "\n"), fmt + result.stderr)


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


class SingleFileGenerateTests(GenerateTestsBase):
    def expected_files(self, case):
        return [f"{case['id']}.f32" if case["pixelFormat"].endswith("Float32") else f"{case['id']}.pam"]

    def generate_and_check(self):
        out, cases = self.generate_twice()
        self.check_covering(out, cases)
        return out, cases


class TgaGenerateTests(SingleFileGenerateTests, unittest.TestCase):
    fmt = "tga"

    def test_deterministic_and_covering(self):
        self.generate_and_check()


class PnmGenerateTests(SingleFileGenerateTests, unittest.TestCase):
    fmt = "pnm"

    def test_deterministic_and_covering(self):
        out, cases = self.generate_and_check()
        floats = [case for case in cases if case["pixelFormat"].endswith("Float32") and case["outcome"] == "decode"]
        self.assertEqual({case["pixelFormat"] for case in floats}, {"GrayFloat32", "RgbFloat32"})
        for case in floats:
            # A float reference has no header: the case carries its size.
            self.assertEqual(case["channels"], 1 if case["pixelFormat"] == "GrayFloat32" else 3, case["id"])
            if not case["warnings"]:
                size = os.path.getsize(os.path.join(out, "expected", f"{case['id']}.f32"))
                self.assertEqual(size, 4 * case["width"] * case["height"] * case["channels"], case["id"])


class QoiGenerateTests(SingleFileGenerateTests, unittest.TestCase):
    fmt = "qoi"

    def test_deterministic_and_covering(self):
        self.generate_and_check()


class ListTests(unittest.TestCase):
    def test_lists_b_and_i_are_recorded(self):
        self.check_lists("BI")

    def test_lists_t_n_and_q_are_recorded(self):
        rows = self.check_lists("TNQ")
        self.assertEqual(rows["T", "b"]["verdict"], "excluded")
        self.assertRegex(rows["T", "h"]["quote"], r"stb_image\.h.*\blines? \d+")

    def check_lists(self, names):
        with open(os.path.join(CONFORMANCE, "simple_lists.json"), encoding="utf-8") as f:
            rows = [row for row in json.load(f) if row["list"] in names]
        for name in names:
            self.assertEqual(sorted(row["row"] for row in rows if row["list"] == name), list(LIST_ROWS[name]), name)
        for row in rows:
            label = f"{row['list']} ({row['row']})"
            for field in ("expected", "reference", "quote"):
                self.assertTrue(isinstance(row.get(field), str) and row[field].strip(), (label, field))
            self.assertIn(row.get("verdict"), VERDICTS, label)
            if row["verdict"] == "owner":
                self.assertTrue(isinstance(row.get("ruling"), str) and row["ruling"].strip(), label)
            else:
                self.assertNotIn("ruling", row, label)
        return {(row["list"], row["row"]): row for row in rows}


if __name__ == "__main__":
    unittest.main()
