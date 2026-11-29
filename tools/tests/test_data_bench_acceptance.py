"""Acceptance tests for the data benchmark rows spec, written from the spec's statements.

The reference tool efcore-bench has no test project (spec 3.11); its static statements are checked here.
Run: python3 -m unittest tools/tests/test_data_bench_acceptance.py
"""

import glob
import os
import re
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
EFCORE = os.path.join(ROOT, "tools", "benchmarks", "efcore")


def read(path):
    with open(path, encoding="utf-8") as handle:
        return handle.read()


class DataBenchAcceptance(unittest.TestCase):
    def test_a15_reference_stays_out_of_the_solution(self):
        self.assertTrue(os.path.isfile(os.path.join(EFCORE, "EfCoreBench.csproj")))
        self.assertNotIn("EfCoreBench", read(os.path.join(ROOT, "Darkraise Framework.slnx")))
        for project in glob.glob(os.path.join(ROOT, "**", "*.csproj"), recursive=True):
            if os.path.commonpath([project, EFCORE]) == EFCORE:
                continue
            self.assertNotIn("EfCoreBench", read(project), project)
        for project in ("src/Darkraise/Darkraise.csproj", "tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj"):
            self.assertNotIn("PackageReference", read(os.path.join(ROOT, project)), project)

    def test_a19_seed_never_creates_or_drops_a_database(self):
        sources = [p for p in glob.glob(os.path.join(EFCORE, "**", "*"), recursive=True)
                   if os.path.isfile(p) and os.sep + "bin" + os.sep not in p and os.sep + "obj" + os.sep not in p]
        self.assertTrue(sources)
        for path in sources:
            text = read(path).lower()
            for banned in ("create database", "drop database", "ensurecreated", "ensuredeleted"):
                self.assertNotIn(banned, text, path)
        self.assertIn("CreateTablesAsync", read(os.path.join(EFCORE, "BenchContext.cs")))

    def test_a20_reference_refuses_unknown_tls(self):
        program = read(os.path.join(EFCORE, "Program.cs"))
        parser = re.search(r"static int ReadConnection\(.*?\n    \}\n", program, re.S)
        self.assertIsNotNone(parser, "no ReadConnection parser in Program.cs")
        self.assertIn("tls", parser.group(0))
        self.assertIn("return 2", parser.group(0))

    def test_a18_registers_closed(self):
        media = register_row("docs/dforge/registers/2026-11-27-portable-benchmark-harness.md", "6")
        self.assertEqual("done", media[4])
        self.assertIn("data-benchmark-rows", media[5])
        data = register_row("docs/dforge/registers/2026-11-28-data-programme.md", "9")
        self.assertIn("docs/dforge/specs/2026-11-29-data-benchmark-rows-design.md", data[2])


def register_row(path, number):
    for line in read(os.path.join(ROOT, path)).splitlines():
        cells = [cell.strip() for cell in line.strip().strip("|").split("|")]
        if line.startswith("|") and cells[0] == number:
            return cells
    raise AssertionError(f"{path} has no row {number}")

if __name__ == "__main__":
    unittest.main()
