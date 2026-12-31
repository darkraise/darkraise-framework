import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
RUN = os.path.join(ROOT, "tools", "benchmarks", "run.py")
TABLE = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "rows.json")
# The row, its native and its corpus.
NEW_ROWS = {
    "serve.jpeg.tiers": ("serve", "benchmark.serve"),
    "avif.encode.s6": ("avif", "benchmark.png"),
    "avif.encode.s9": ("avif", "benchmark.png"),
    "avif.decode": ("avif", "benchmark.png"),
    "heic.encode.slow": ("heic", "benchmark.png"),
    "heic.encode.fast": ("heic", "benchmark.png"),
    "jxl.encode.lossless.e3": ("jxl", "benchmark.png"),
    "jxl.encode.lossless.e7": ("jxl", "benchmark.png"),
    "jxl.recompress": ("jxl", "benchmark.jpeg"),
    "jxl.encode.d1.e3": ("jxl", "benchmark.png"),
    "jxl.encode.d1.e5": ("jxl", "benchmark.png"),
    "jxl.encode.d1.e7": ("jxl", "benchmark.png"),
}
# A published darkraise-bench (NativeAOT); without it, or on a host run.py refuses, the local run is skipped.
BENCH = os.environ.get("DARKRAISE_BENCH")


def load_table():
    with open(TABLE, encoding="utf-8") as f:
        return json.load(f)


class Jpeg2000RowsTests(unittest.TestCase):
    """OpenJPEG at the conformance corpus's pin, built as its own CMake builds a release."""

    def test_rows_and_native(self):
        table = load_table()
        rows = {row["id"]: row for row in table["rows"] if row["native"] == "jpeg2000"}
        expected = {
            "jpeg2000.decode.lossless": ("exact", {"photos": 8}),
            "jpeg2000.decode.lossy": ("self", {"photos": 8, "ratio": 10}),
            "jpeg2000.encode.lossless": ("self", {"photos": 8}),
        }
        self.assertEqual(list(expected), list(rows))
        source_path = os.path.join(ROOT, "tools", "benchmarks", "jpeg2000_bench.c")
        with open(source_path, encoding="utf-8") as f:
            source = f.read()
        for row_id, (compare, options) in expected.items():
            row = rows[row_id]
            self.assertEqual(("benchmark.png", compare, options, 2.0, False),
                             (row["corpus"], row["compare"], row["options"], row["bar"], row["gated"]))
            self.assertEqual("jpeg2000." + row["operation"], row_id)
            # jpeg2000_bench refuses any other text than the one run.py passes.
            text = json.dumps(options, separators=(",", ":")).replace('"', '\\"')
            self.assertIn(f'{{"{row["operation"]}", "{text}"', source)
        native = table["natives"]["jpeg2000"]
        self.assertEqual("tools/benchmarks/jpeg2000_bench.c", native["source"])
        self.assertIn("conformance/jpeg2000/source.json", native["build"])
        self.assertIn("-DCMAKE_BUILD_TYPE=Release", native["build"])


class NewRowsTests(unittest.TestCase):
    def test_new_rows_declared(self):
        table = load_table()
        rows = {row["id"]: row for row in table["rows"]}
        for row_id, (native, corpus) in NEW_ROWS.items():
            with self.subTest(row_id):
                self.assertIn(row_id, rows)
                row = rows[row_id]
                self.assertIs(row["gated"], False)
                self.assertEqual(row["bar"], 2.0)
                self.assertEqual(row["native"], native)
                self.assertEqual(row["corpus"], corpus)
                self.assertEqual(row["compare"], "self")
        self.assertEqual(rows["serve.jpeg.tiers"]["operation"], "tiers")
        self.assertEqual(rows["serve.jpeg.tiers"]["options"], {"tiers": [2048, 1024, 320], "quality": 75, "effort": 4})
        for speed in (6, 9):
            row = rows[f"avif.encode.s{speed}"]
            self.assertEqual(row["operation"], f"encode.s{speed}")
            self.assertEqual(row["options"], {"quality": 60, "speed": speed, "photos": 8})
        self.assertEqual(rows["avif.decode"]["operation"], "decode")
        self.assertEqual(rows["avif.decode"]["options"], {"quality": 60, "speed": 6, "photos": 8})
        for effort in ("slow", "fast"):
            row = rows[f"heic.encode.{effort}"]
            self.assertEqual(row["operation"], f"encode.{effort}")
            self.assertEqual(row["options"], {"quality": 60, "photos": 8})
        for row_id, photos in (("jxl.encode.lossless.e3", 8), ("jxl.encode.lossless.e7", 2), ("jxl.recompress", 8),
                               ("jxl.encode.d1.e3", 8), ("jxl.encode.d1.e5", 8), ("jxl.encode.d1.e7", 4)):
            self.assertEqual((rows[row_id]["operation"], rows[row_id]["options"]), (row_id[4:], {"photos": photos}))
        for native, source in (("serve", "tools/benchmarks/serve_bench.c"), ("avif", "tools/benchmarks/avif_bench.c"),
                               ("heic", "tools/benchmarks/heic_bench.c"),
                               ("jxl", "tools/benchmarks/jxl_bench.c")):
            with self.subTest(native):
                self.assertEqual(table["natives"][native]["source"], source)
                self.assertIs(table["natives"][native]["lossy"], True)
                self.assertTrue(os.path.isfile(os.path.join(ROOT, source)), source)
        proc = subprocess.run([sys.executable, RUN, "--list"], capture_output=True, text=True, timeout=120)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        listed = proc.stdout.split()
        self.assertEqual(listed, [row["id"] for row in table["rows"]])
        for row_id in NEW_ROWS:
            self.assertIn(row_id, listed)

    def test_avif_native_builds_libaom_with_its_simd(self):
        build = load_table()["natives"]["avif"]["build"]
        self.assertNotIn("AOM_TARGET_CPU=generic", build)
        self.assertIn("apply_edits", build)
        self.assertIn('"libaom"', build)
        self.assertIn('"libavif"', build)
        self.assertIn('"dav1d"', build)
        self.assertIn("-DAVIF_CODEC_DAV1D=SYSTEM", build)
        self.assertNotIn("enable_asm=false", build)

    def test_heic_native_is_the_pinned_kvazaar_with_its_vector_kernels(self):
        build = load_table()["natives"]["heic"]["build"]
        self.assertIn('load_pins()["kvazaar"]', build)
        self.assertIn("-DCMAKE_BUILD_TYPE=Release", build)
        self.assertNotIn("KVAZAAR_DISABLE", build)
        with open(os.path.join(ROOT, "tools", "benchmarks", "heic_bench.c"), encoding="utf-8") as f:
            self.assertNotIn("cpuid", f.read())

    def test_jxl_native_is_the_pinned_libjxl_as_released(self):
        build = load_table()["natives"]["jxl"]["build"]
        self.assertIn("jxl_encode_build.unpack_source", build)
        self.assertIn("-DCMAKE_BUILD_TYPE=Release", build)
        self.assertNotIn("HWY_", build)
        self.assertNotIn("patches", build)
        with open(os.path.join(ROOT, "tools", "conformance", "jxl_encode_tools.json"), encoding="utf-8") as f:
            pins = json.load(f)
        self.assertIn(f"libjxl {pins['libjxl']['version']} ", build)
        self.assertNotIn("HWY", " ".join(pins["options"]))

    def test_plan_names_the_corpora(self):
        for rows, corpora in (("serve.*,avif.*,heic.*", "benchmark.png benchmark.serve"), ("jxl.*", "benchmark.jpeg benchmark.png")):
            with self.subTest(rows):
                proc = subprocess.run([sys.executable, RUN, "--plan", "--rows", rows], capture_output=True, text=True,
                                      timeout=120)
                self.assertEqual((proc.returncode, proc.stdout), (0, f"corpora: {corpora}\nservices: \n"), proc.stderr)

    @unittest.skipUnless(BENCH and os.access(BENCH, os.X_OK), "DARKRAISE_BENCH names no published darkraise-bench")
    def test_rows_run_locally(self):
        preflight = subprocess.run([sys.executable, RUN, "--preflight"], capture_output=True, text=True, timeout=120)
        if preflight.returncode != 0:
            self.skipTest(preflight.stdout.strip())
        directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, directory, True)
        out = os.path.join(directory, "report.json")
        rows = ["serve.jpeg.tiers", "avif.encode.s9"]
        proc = subprocess.run(
            [sys.executable, RUN, "--managed", BENCH, "--out", out, "--rows", ",".join(rows), "--rounds", "1",
             "--passes", "1", "--warmup", "0", "--timeout", "1800"],
            capture_output=True, text=True, timeout=3600,
        )
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        with open(out, encoding="utf-8") as f:
            report = json.load(f)
        self.assertEqual([row["id"] for row in report["rows"]], rows)
        for row in report["rows"]:
            with self.subTest(row["id"]):
                self.assertIsNone(row["error"])
                self.assertGreater(row["ratio"], 0)
        avif = report["rows"][1]
        self.assertEqual(len(avif["bytesOut"]["managed"]), len(avif["bytesOut"]["native"]))
        self.assertGreater(avif["sizeRatio"], 0)


if __name__ == "__main__":
    unittest.main()
