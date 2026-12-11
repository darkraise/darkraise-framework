"""Acceptance QA for the WebP codec spec, A2: the generator's libwebp_tests.md5 cross-check.

The real check needs dwebp and the pinned libwebp-test-data suite, which only a corpus=true dispatch fetches; these
tests hold the cross-check function to its contract with a stand-in dwebp, and the generator to calling it on the
suite's pinned list.
"""

import hashlib
import json
import os
import stat
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools" / "conformance"))
import generate  # noqa: E402

FAKE_DWEBP = """#!{python}
import sys
fmt, target, source = sys.argv[1][1:], sys.argv[3], sys.argv[4]
with open(target, "wb") as f:
    f.write(("OUT:" + source.rsplit("/", 1)[-1].removesuffix(".webp") + ":" + fmt).encode())
"""


def md5_of(name, fmt):
    return hashlib.md5(f"OUT:{name}:{fmt}".encode()).hexdigest()


class CrossCheck(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.TemporaryDirectory()
        self.addCleanup(self.dir.cleanup)
        self.root = Path(self.dir.name)
        self.dwebp = self.root / "dwebp"
        self.dwebp.write_text(FAKE_DWEBP.format(python=sys.executable))
        self.dwebp.chmod(self.dwebp.stat().st_mode | stat.S_IXUSR)
        self.paths = {}
        for name in ("a", "b"):
            path = self.root / f"{name}.webp"
            path.write_bytes(b"x")
            self.paths[name] = str(path)

    def write_list(self, lines):
        path = self.root / "libwebp_tests.md5"
        path.write_text("".join(f"{digest}  {name}\n" for digest, name in lines))
        self.paths["libwebp_tests.md5"] = str(path)

    def check(self, formats):
        work = self.root / f"work-{len(list(self.root.glob('work-*')))}"
        work.mkdir()
        generate.webp_suite_cross_check(str(self.dwebp), self.paths, formats, str(work))

    def test_a2_the_cross_check_passes_when_every_listed_md5_matches_in_each_format(self):
        self.write_list([(md5_of("a", "pam"), "a.pam"), (md5_of("a", "ppm"), "a.ppm"), (md5_of("b", "pam"), "b.pam")])
        self.check(["pam", "ppm"])

    def test_a2_the_cross_check_fails_naming_the_file_when_one_md5_differs(self):
        self.write_list([(md5_of("a", "pam"), "a.pam"), ("0" * 32, "b.pam")])
        with self.assertRaises(generate.GenerateError) as raised:
            self.check(["pam"])
        self.assertIn("b", str(raised.exception))
        self.assertIn("pam", str(raised.exception))

    def test_a2_the_cross_check_fails_when_the_list_names_an_input_the_suite_does_not_pin(self):
        self.write_list([(md5_of("a", "pam"), "a.pam"), (md5_of("c", "pam"), "c.pam")])
        with self.assertRaises(generate.GenerateError):
            self.check(["pam"])

    def test_a2_the_cross_check_fails_when_it_checks_nothing(self):
        self.write_list([(md5_of("a", "bmp"), "a.bmp")])
        with self.assertRaises(generate.GenerateError):
            self.check(["pam"])

    def test_a2_only_the_formats_asked_for_are_run(self):
        self.write_list([(md5_of("a", "pam"), "a.pam"), ("0" * 32, "a.tiff")])
        self.check(["pam"])


class GeneratorWiring(unittest.TestCase):
    def test_a2_the_suite_pins_the_md5_list_and_the_generator_runs_the_cross_check_before_it_writes_a_reference(self):
        source = json.loads((ROOT / "tests/assets/verification/conformance/webp-suite/source.json").read_text())
        suite = source["suite"]
        self.assertIn("libwebp_tests.md5", suite["files"])
        self.assertIn("pam", suite["md5Formats"])
        text = (ROOT / "tools/conformance/generate.py").read_text()
        body = text[text.index("def generate_webp_suite") :]
        self.assertLess(body.index("webp_suite_cross_check("), body.index('"--version"'))

    def test_a2_the_manifest_of_the_suite_has_no_pending_mark_and_every_unexcluded_file_is_a_case(self):
        base = ROOT / "tests/assets/verification/conformance/webp-suite"
        manifest = json.loads((base / "manifest.json").read_text())
        source = json.loads((base / "source.json").read_text())
        excluded = {e["id"] for e in source.get("excluded", [])}
        cases = {c["id"] for c in manifest["cases"]}
        self.assertFalse([c["id"] for c in manifest["cases"] if "pending" in c])
        pinned = {n.removesuffix(".webp") for n in source["suite"]["files"] if n.endswith(".webp")}
        self.assertEqual(pinned - excluded, cases)


if __name__ == "__main__":
    unittest.main()
