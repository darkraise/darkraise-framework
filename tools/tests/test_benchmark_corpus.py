import hashlib
import json
import os
import re
import subprocess
import unittest
import xml.etree.ElementTree as ElementTree

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
PNG_BENCH = os.path.join(ROOT, "tools", "benchmarks", "png_bench.c")
BENCHMARK = os.path.join(ROOT, "tests", "assets", "verification", "benchmark", "png")
LFS_VERSION = "version https://git-lfs.github.com/spec/v1"


def load_source():
    with open(os.path.join(BENCHMARK, "source.json"), encoding="utf-8") as f:
        return json.load(f)


class CorpusTests(unittest.TestCase):
    def test_every_image_matches_its_pin(self):
        pins = {entry["name"]: entry for entry in load_source()["files"]}
        images = os.path.join(BENCHMARK, "images")
        self.assertEqual(len(pins), 24)
        self.assertEqual(sorted(os.listdir(images)), sorted(pins))
        for name, pin in sorted(pins.items()):
            with self.subTest(name):
                with open(os.path.join(images, name), "rb") as f:
                    data = f.read()
                if data.startswith(LFS_VERSION.encode()):
                    fields = dict(line.split(" ", 1) for line in data.decode("ascii").splitlines() if " " in line)
                    self.assertEqual(fields["oid"], "sha256:" + pin["sha256"])
                    self.assertEqual(int(fields["size"]), pin["size"])
                else:
                    self.assertEqual(len(data), pin["size"])
                    self.assertEqual(hashlib.sha256(data).hexdigest(), pin["sha256"])

    def test_source_json(self):
        source = load_source()
        self.assertEqual(source["schemaVersion"], 1)
        self.assertEqual(source["licence"], "released by the Eastman Kodak Company for unrestricted usage")
        self.assertTrue(source["licenceSource"].startswith("secondary citation"), source["licenceSource"])
        names = [entry["name"] for entry in source["files"]]
        self.assertEqual(len(names), 24)
        self.assertEqual(names, sorted(names))
        self.assertEqual(sum(entry["size"] for entry in source["files"]), 15394305)

    def test_attributes(self):
        for relative, expected in (("images/kodim01.png", "lfs"), ("source.json", "unspecified")):
            with self.subTest(relative):
                path = os.path.relpath(os.path.join(BENCHMARK, relative), ROOT)
                proc = subprocess.run(["git", "check-attr", "filter", "--", path], cwd=ROOT, capture_output=True, text=True,
                                      timeout=60)
                self.assertEqual(proc.returncode, 0, proc.stderr)
                self.assertTrue(proc.stdout.strip().endswith(f"filter: {expected}"), proc.stdout)


class HarnessProjectTests(unittest.TestCase):
    HARNESS = "tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj"

    def test_solution_lists_the_harness(self):
        solution = ElementTree.parse(os.path.join(ROOT, "Darkraise Framework.slnx"))
        self.assertIn(self.HARNESS, [project.get("Path") for project in solution.iter("Project")])

    def test_harness_references_only_core(self):
        harness = ElementTree.parse(os.path.join(ROOT, self.HARNESS))
        self.assertEqual([r.get("Include") for r in harness.iter("ProjectReference")], ["../../src/Darkraise/Darkraise.csproj"])
        self.assertEqual(list(harness.iter("PackageReference")), [])
        tests = ElementTree.parse(os.path.join(ROOT, "tests", "Darkraise.Tests", "Darkraise.Tests.csproj"))
        self.assertIn("../Darkraise.Benchmarks/Darkraise.Benchmarks.csproj", [r.get("Include") for r in tests.iter("ProjectReference")])


class PngBenchSourceTests(unittest.TestCase):
    def test_encode_sets_every_deflate_setting(self):
        with open(PNG_BENCH, encoding="utf-8") as f:
            source = f.read()
        for pattern in (
            r"png_set_compression_level\(\s*\w+\s*,\s*Z_DEFAULT_COMPRESSION\s*\)",
            r"png_set_compression_strategy\(\s*\w+\s*,\s*Z_DEFAULT_STRATEGY\s*\)",
            r"png_set_compression_window_bits\(\s*\w+\s*,\s*15\s*\)",
            r"png_set_compression_mem_level\(\s*\w+\s*,\s*8\s*\)",
            r"png_set_compression_buffer_size\(\s*\w+\s*,\s*1048576\s*\)",
            r"png_set_filter\(\s*\w+\s*,\s*0\s*,\s*PNG_ALL_FILTERS\s*\)",
        ):
            with self.subTest(pattern=pattern):
                self.assertRegex(source, pattern)


if __name__ == "__main__":
    unittest.main()
