"""tools/conformance/hevc_vectors.py: the trace cut, its refusals, the committed hevc-vectors files, and (where
hevc_build.py's references are built) a regenerated kernel and the syntax trace of a stream HM encodes here."""

import hashlib
import json
import os
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
CONFORMANCE = os.path.join(os.path.dirname(HERE), "conformance")
sys.path.insert(0, CONFORMANCE)

import hevc_build  # noqa: E402
import hevc_vectors  # noqa: E402

TRACE = """Decoder trace header
@ slice_segment 0 0 0 0 0
@ ctu 0 0 0
@ split_cu_flag 0 0 1
@ ctu 64 0 1
@ part_mode 64 0 0
@ ctu 0 64 2
@ part_mode 0 64 1
"""


def references_built():
    return not hevc_build.check(hevc_build.load_pins())


def write_corpus(work, cases, files):
    for name, data in files.items():
        os.makedirs(os.path.dirname(os.path.join(work, name)), exist_ok=True)
        with open(os.path.join(work, name), "wb") as f:
            f.write(data)
    with open(os.path.join(work, "cases.json"), "w", encoding="utf-8") as f:
        json.dump({"cases": cases}, f)


class FirstCtusTests(unittest.TestCase):
    def test_keeps_the_lines_before_the_next_ctu(self):
        self.assertEqual(hevc_vectors.first_ctus(TRACE, 2),
                         ["slice_segment 0 0 0 0 0", "ctu 0 0 0", "split_cu_flag 0 0 1", "ctu 64 0 1",
                          "part_mode 64 0 0"])

    def test_all_ctus_of_the_trace(self):
        self.assertEqual(len(hevc_vectors.first_ctus(TRACE, 3)), 7)

    def test_refuses_more_ctus_than_traced(self):
        with self.assertRaisesRegex(hevc_vectors.VectorError, "3 CTUs, fewer than the 4"):
            hevc_vectors.first_ctus(TRACE, 4)


class RefusalTests(unittest.TestCase):
    def test_unknown_kernel(self):
        with self.assertRaisesRegex(hevc_vectors.VectorError, "unknown kernel 'idct'"):
            hevc_vectors.generate("idct", tempfile.gettempdir())

    def test_file_above_the_cap(self):
        vectors = {"kernel": "sao", "hm": "HM-18.0", "cases": [{"in": {"x": "00" * 200}, "out": {}}]}
        saved = hevc_vectors.MAX_BYTES
        hevc_vectors.MAX_BYTES = 100
        try:
            with tempfile.TemporaryDirectory() as work:
                with self.assertRaisesRegex(hevc_vectors.VectorError, "above 100"):
                    hevc_vectors.write("sao", vectors, work)
                self.assertEqual(os.listdir(work), [])
        finally:
            hevc_vectors.MAX_BYTES = saved

    def test_corpus_without_cases(self):
        with tempfile.TemporaryDirectory() as work:
            with self.assertRaisesRegex(hevc_vectors.VectorError, "does not exist"):
                hevc_vectors.trace_records(work, hevc_build.load_pins())

    def test_corpus_without_a_traced_case(self):
        with tempfile.TemporaryDirectory() as work:
            write_corpus(work, [{"id": "a", "file": "cases/a.hevc", "sha256": "0" * 64}], {"cases/a.hevc": b"x"})
            with self.assertRaisesRegex(hevc_vectors.VectorError, "no case"):
                hevc_vectors.trace_records(work, hevc_build.load_pins())

    def test_bad_ctu_count(self):
        with tempfile.TemporaryDirectory() as work:
            write_corpus(work, [{"id": "a", "file": "cases/a.hevc", "sha256": "0" * 64, "trace": 0}],
                         {"cases/a.hevc": b"x"})
            with self.assertRaisesRegex(hevc_vectors.VectorError, "not a positive CTU count"):
                hevc_vectors.trace_records(work, hevc_build.load_pins())

    def test_stale_case(self):
        with tempfile.TemporaryDirectory() as work:
            write_corpus(work, [{"id": "a", "file": "cases/a.hevc", "sha256": "0" * 64, "trace": 1}],
                         {"cases/a.hevc": b"x"})
            with self.assertRaisesRegex(hevc_vectors.VectorError, "LFS pointer"):
                hevc_vectors.trace_records(work, hevc_build.load_pins())

    def test_cli_wants_kernels_or_all(self):
        result = subprocess.run([sys.executable, os.path.join(CONFORMANCE, "hevc_vectors.py")], capture_output=True,
                                text=True, timeout=60)
        self.assertEqual(result.returncode, 2)


class CommittedTests(unittest.TestCase):
    def test_every_harness_kernel_is_committed_at_the_pin(self):
        version = hevc_build.load_pins()["hm"]["version"]
        names = sorted(os.listdir(hevc_vectors.DEFAULT_OUT))
        self.assertTrue(set(f"{kernel}.json" for kernel in hevc_vectors.HARNESS_KERNELS) <= set(names), names)
        for name in names:
            path = os.path.join(hevc_vectors.DEFAULT_OUT, name)
            self.assertIn(name[:-len(".json")], hevc_vectors.KERNELS, name)
            self.assertLessEqual(os.path.getsize(path), hevc_vectors.MAX_BYTES, name)
            with open(path, encoding="utf-8") as f:
                vectors = json.load(f)
            self.assertEqual(vectors["kernel"], name[:-len(".json")])
            self.assertEqual(vectors["hm"], version, name)
            self.assertTrue(vectors["cases"], name)


@unittest.skipUnless(references_built(), "hevc_build.py's references are not built")
class ReferenceTests(unittest.TestCase):
    def test_a_regenerated_kernel_equals_the_committed_file(self):
        with tempfile.TemporaryDirectory() as work:
            path = hevc_vectors.generate("cabac-init", work)
            with open(path, "rb") as f, open(os.path.join(hevc_vectors.DEFAULT_OUT, "cabac-init.json"), "rb") as g:
                self.assertEqual(f.read(), g.read())

    def test_syntax_trace_of_an_encoded_stream(self):
        pins = hevc_build.load_pins()
        with tempfile.TemporaryDirectory() as work:
            width, height = 128, 64
            luma = bytes((x * 2 + y * 3) & 255 for y in range(height) for x in range(width))
            with open(os.path.join(work, "in.yuv"), "wb") as f:
                f.write(luma + bytes([128]) * (width * height // 2))
            os.makedirs(os.path.join(work, "corpus", "cases"))
            stream = os.path.join(work, "corpus", "cases", "a.hevc")
            config = os.path.join(hevc_build.source_dir("HM", pins), "cfg", "encoder_intra_main.cfg")
            subprocess.run([hevc_build.tool_path("TAppEncoder", pins), "-c", config, "-i",
                            os.path.join(work, "in.yuv"), "-wdt", str(width), "-hgt", str(height), "-fr", "1", "-f",
                            "1", "-q", "32", "-b", stream, "-o", "/dev/null"], check=True, capture_output=True,
                           timeout=300)
            with open(stream, "rb") as f:
                digest = hashlib.sha256(f.read()).hexdigest()
            corpus = os.path.join(work, "corpus")
            with open(os.path.join(corpus, "cases.json"), "w", encoding="utf-8") as f:
                json.dump({"cases": [{"id": "a", "file": "cases/a.hevc", "sha256": digest, "trace": 1},
                                     {"id": "b", "file": "cases/a.hevc", "sha256": digest}]}, f)
            path = hevc_vectors.generate("syntax-trace", os.path.join(work, "out"), corpus=corpus)
            with open(path, encoding="utf-8") as f:
                vectors = json.load(f)
            self.assertEqual((vectors["kernel"], vectors["source"], vectors["hm"]),
                             ("syntax-trace", "conformance/hevc", pins["hm"]["version"]))
            [case] = vectors["cases"]
            self.assertEqual((case["id"], case["sha256"], case["ctus"]), ("a", digest, 1))
            self.assertTrue(case["trace"][0].startswith("slice_segment 0 0 "), case["trace"][0])
            self.assertEqual([line for line in case["trace"] if line.startswith("ctu ")], ["ctu 0 0 0"])
            self.assertIn("end_of_slice_segment_flag", {line.split(" ", 1)[0] for line in case["trace"]})

            with open(os.path.join(corpus, "cases.json"), "w", encoding="utf-8") as f:
                json.dump({"cases": [{"id": "a", "file": "cases/a.hevc", "sha256": digest, "trace": 3}]}, f)
            with self.assertRaisesRegex(hevc_vectors.VectorError, "a: the trace holds 2 CTUs, fewer than the 3"):
                hevc_vectors.generate("syntax-trace", os.path.join(work, "out"), corpus=corpus)


if __name__ == "__main__":
    unittest.main()
