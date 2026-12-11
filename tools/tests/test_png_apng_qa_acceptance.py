import importlib.util
import json
import os
import subprocess
import sys
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
FUZZ = os.path.join(ROOT, "tests", "assets", "verification", "fuzz")
CAMPAIGN_FLOOR_SECONDS = 61 * 60


def load_run():
    spec = importlib.util.spec_from_file_location("qa_fuzz_run", os.path.join(ROOT, "tools", "fuzz", "run.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def source(*parts):
    with open(os.path.join(ROOT, *parts), encoding="utf-8") as handle:
        return handle.read()


class A20FuzzLedger(unittest.TestCase):
    def ledger(self, target):
        with open(os.path.join(FUZZ, target, "campaigns.jsonl"), encoding="utf-8") as handle:
            return [json.loads(line) for line in handle if line.strip()]

    def test_png_decode_and_jpeg_decode_each_hold_a_clean_61_minute_campaign_on_the_current_code(self):
        run = load_run()
        for target in ("png-decode", "jpeg-decode"):
            with self.subTest(target=target):
                lines = [line for line in self.ledger(target) if line.get("sourcePaths")]
                current = [line for line in lines if run.code_hash(ROOT, line["sourcePaths"]) == line["codeHash"]]
                clean = [line for line in current if line["findings"] == 0 and line["cpuSeconds"] >= CAMPAIGN_FLOOR_SECONDS]
                self.assertTrue(
                    clean,
                    f"{target}: no ledger line of at least {CAMPAIGN_FLOOR_SECONDS} s with no finding matches the current code hash",
                )
                self.assertFalse([line for line in current if line["findings"] > 0], f"{target}: a finding at the current hash")

    def test_the_ledger_campaign_lists_the_new_source_paths(self):
        for target, paths in (
            ("png-decode", ("AnimationInfo.cs", "IFrameSink.cs", "ExifOrientation.cs")),
            ("jpeg-decode", ("ExifOrientation.cs",)),
        ):
            with self.subTest(target=target):
                lines = [line for line in self.ledger(target) if line.get("sourcePaths")]
                self.assertTrue(lines)
                last = lines[-1]["sourcePaths"]
                for path in paths:
                    self.assertTrue(any(entry.endswith(path) for entry in last), f"{target}: {path} is not a source path of its last campaign")

    def test_the_fuzz_floor_gate_prints_met(self):
        result = subprocess.run(
            [sys.executable, os.path.join(ROOT, "tools", "gates", "fuzz_floor.py"), "--repo", ROOT],
            capture_output=True,
            text=True,
            timeout=300,
        )
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("fuzz floor: met", result.stdout)


class A24BenchRows(unittest.TestCase):
    def rows(self):
        return {row["id"]: row for row in json.loads(source("tests", "Darkraise.Benchmarks", "rows.json"))["rows"]}

    def test_png_encode_auto_is_a_row_against_libpng_with_the_exact_compare(self):
        row = self.rows()["png.encode.auto"]
        self.assertEqual("png", row["native"])
        self.assertEqual("exact", row["compare"])
        self.assertEqual("encode", row["operation"])
        self.assertEqual("benchmark.png", row["corpus"])
        self.assertEqual(2.0, row["bar"])
        self.assertIs(False, row["gated"])

    def test_png_decode_and_png_encode_are_still_rows(self):
        rows = self.rows()
        for name, operation in (("png.decode", "decode"), ("png.encode", "encode")):
            with self.subTest(row=name):
                self.assertIn(name, rows)
                self.assertEqual(operation, rows[name]["operation"])
                self.assertEqual("png", rows[name]["native"])

    def test_the_runner_plans_the_three_rows_and_the_harness_registers_them(self):
        for selection in ("png.encode.auto", "png.decode", "png.encode"):
            with self.subTest(row=selection):
                result = subprocess.run(
                    [sys.executable, os.path.join(ROOT, "tools", "benchmarks", "run.py"), "--plan", "--rows", selection],
                    capture_output=True,
                    text=True,
                    timeout=120,
                    cwd=ROOT,
                )
                self.assertEqual(0, result.returncode, result.stdout + result.stderr)
                self.assertIn("benchmark.png", result.stdout)
        harness = source("tests", "Darkraise.Benchmarks", "BenchCommand.cs")
        for name in ("PngEncodeRow.AutoId", "PngEncodeRow.Id"):
            self.assertIn(name, harness)

    def test_the_bench_dispatch_job_passes_the_selection_to_the_runner(self):
        workflow = source(".github", "workflows", "ci.yml")
        self.assertIn("bench_rows", workflow)
        self.assertIn("tools/benchmarks/run.py", workflow)


if __name__ == "__main__":
    unittest.main()
