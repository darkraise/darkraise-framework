import filecmp
import json
import os
import struct
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
CORPUS = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "icc")
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "conformance"))

INTENTS = {
    "perceptual": "Perceptual",
    "relative": "RelativeColorimetric",
    "saturation": "Saturation",
    "absolute": "AbsoluteColorimetric",
}
CASE_KEYS = {"id", "source", "target", "intent", "bpc", "sourceFormat", "targetFormat", "path", "samples", "expected"}
SAMPLE_COUNT = 9**4 + 4096


def load(name):
    with open(os.path.join(CORPUS, name), encoding="utf-8") as f:
        return json.load(f)


class SourcePinTests(unittest.TestCase):
    def test_pin_and_mismatch(self):
        import icc_generate
        from generate import GenerateError, file_sha256

        pin = load("source.json")["lcms2"]
        self.assertTrue(pin["url"].endswith("lcms2-2.19.1.tar.gz"))
        self.assertRegex(pin["sha256"], r"\A[0-9a-f]{64}\Z")
        self.assertEqual("MIT", pin["licence"])

        with tempfile.TemporaryDirectory() as work:
            path = os.path.join(work, "other.tar.gz")
            with open(path, "wb") as f:
                f.write(b"not the archive")
            icc_generate.check_pin(path, file_sha256(path))
            with self.assertRaises(GenerateError) as raised:
                icc_generate.check_pin(path, pin["sha256"])
            self.assertIn(pin["sha256"], str(raised.exception))
            self.assertIn(file_sha256(path), str(raised.exception))


class SliceTests(unittest.TestCase):
    def test_slice_cases(self):
        document = load("cases.json")
        self.assertEqual(1, document["schemaVersion"])
        self.assertEqual(
            {"precise": {"u16": 32, "f32": 0.0005}, "matrix": {"u8": 1, "u16": 257}, "fast8": {"u8": 2}},
            document["tolerances"],
        )
        self.assertEqual([], document["excluded"])

        expected_ids = [f"slice-cmyk-lut16-{intent}-{bpc}" for intent in INTENTS for bpc in ("bpc0", "bpc1")]
        expected_ids += [f"slice-cmyk-lut16-{intent}-bpc1-fast8" for intent in INTENTS]
        cases = {case["id"]: case for case in document["cases"]}
        self.assertEqual(sorted(expected_ids), sorted(cases))
        self.assertEqual(len(expected_ids), len(document["cases"]))

        for case_id, case in cases.items():
            with self.subTest(case=case_id):
                self.assertEqual(CASE_KEYS, set(case))
                intent = case_id.split("-")[3]
                fast = case_id.endswith("-fast8")
                self.assertEqual("cases/profiles/cmyk-lut16.icc", case["source"])
                self.assertEqual("cases/profiles/srgb-lcms.icc", case["target"])
                self.assertEqual(INTENTS[intent], case["intent"])
                self.assertIs("-bpc1" in case_id, case["bpc"])
                self.assertEqual("fast8" if fast else "precise", case["path"])
                self.assertEqual("cmyk8" if fast else "cmyk16", case["sourceFormat"])
                self.assertEqual("rgb8" if fast else "rgb16", case["targetFormat"])
                self.assertEqual("cases/samples/cmyk-slice.u16", case["samples"])
                precise = case_id.removesuffix("-fast8")
                self.assertEqual(f"references/{precise}.u16", case["expected"])
                self.assertEqual(SAMPLE_COUNT * 3 * 2, os.path.getsize(os.path.join(CORPUS, case["expected"])))

        with open(os.path.join(CORPUS, "cases", "samples", "cmyk-slice.u16"), "rb") as f:
            samples = f.read()
        self.assertEqual(85_256, len(samples))
        values = struct.unpack(f"<{len(samples) // 2}H", samples)
        self.assertTrue(all(value % 257 == 0 for value in values))
        self.assertEqual((0, 0, 0, 0, 0, 0, 0, 32 * 257), values[:8])
        self.assertEqual((65535,) * 4, values[9**4 * 4 - 4 : 9**4 * 4])
        self.assertEqual(8, len(os.listdir(os.path.join(CORPUS, "references"))))
        for name in ("cmyk-lut16.icc", "srgb-lcms.icc"):
            with open(os.path.join(CORPUS, "cases", "profiles", name), "rb") as f:
                header = f.read(128)
            self.assertEqual(b"acsp", header[36:40], name)
            self.assertEqual(os.path.getsize(os.path.join(CORPUS, "cases", "profiles", name)),
                             struct.unpack(">I", header[:4])[0], name)

    def test_recorded_facts(self):
        source = load("source.json")
        classes = source["lcms2"]["createdClasses"]
        self.assertEqual({"lab2", "lab4", "xyz"}, set(classes))
        for kind, signature in classes.items():
            self.assertRegex(signature, r"\A[a-z]{4}\Z", kind)

        black = source["slice"]["blackPoints"]
        self.assertEqual("cases/profiles/cmyk-lut16.icc", source["slice"]["profile"])
        self.assertEqual(set(INTENTS.values()), set(black))
        for intent, triple in black.items():
            self.assertEqual(3, len(triple), intent)
            self.assertTrue(all(isinstance(value, float) and 0 <= value < 1 for value in triple), intent)
        self.assertGreater(black["Perceptual"][1], 0.001)
        self.assertGreater(black["RelativeColorimetric"][1], 0.001)
        self.assertEqual([0.0, 0.0, 0.0], black["AbsoluteColorimetric"])

    def test_slice_is_reproducible(self):
        import icc_generate
        from generate import FetchError

        with tempfile.TemporaryDirectory() as work:
            out = os.path.join(work, "icc")
            try:
                self.assertEqual(0, icc_generate.main(["--slice", "--out", out]))
            except FetchError as error:
                self.skipTest(f"the pinned archive is neither cached nor reachable: {error}")
            committed = sorted(
                os.path.relpath(os.path.join(directory, name), CORPUS)
                for directory, _, names in os.walk(CORPUS)
                for name in names
            )
            written = sorted(
                os.path.relpath(os.path.join(directory, name), out)
                for directory, _, names in os.walk(out)
                for name in names
            )
            self.assertEqual(committed, written)
            match, mismatch, errors = filecmp.cmpfiles(CORPUS, out, committed, shallow=False)
            self.assertEqual(([], []), (mismatch, errors))
            self.assertEqual(committed, sorted(match))


if __name__ == "__main__":
    unittest.main()
