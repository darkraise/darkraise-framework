import filecmp
import json
import math
import os
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
CORPUS = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "resample")
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "conformance"))

FILTERS = {"Nearest", "Box", "Bilinear", "Bicubic", "Mitchell", "Lanczos3"}
CASE_KEYS = {"id", "source", "filter", "linearLight", "format", "sourceSize", "targetSize", "expected"}
# format token: (channels, bytes per sample, alpha mode)
FORMATS = {
    "gray8": (1, 1, "none"),
    "rgb8": (3, 1, "none"),
    "rgba8": (4, 1, "straight"),
    "rgba8p": (4, 1, "premultiplied"),
    "rgb16": (3, 2, "none"),
    "rgbaf32": (4, 4, "straight"),
}


def load(name):
    with open(os.path.join(CORPUS, name), encoding="utf-8") as f:
        return json.load(f)


LFS_POINTER = b"version https://git-lfs.github.com/spec/v1"


def require_fetched(test):
    """Skips a test that reads the corpus's Git LFS files when they are pointers (an unfetched checkout)."""
    relative = load("cases.json")["cases"][0]["source"]
    with open(os.path.join(CORPUS, *relative.split("/")), "rb") as f:
        if f.read(len(LFS_POINTER)) == LFS_POINTER:
            test.skipTest(f"{relative} of conformance.resample is not fetched")


def scale_class(case):
    source, target = case["sourceSize"], case["targetSize"]
    wider, taller = target["width"] > source["width"], target["height"] > source["height"]
    narrower, shorter = target["width"] < source["width"], target["height"] < source["height"]
    if narrower and shorter:
        return "down"
    if wider and taller:
        return "up"
    return "anisotropic"


class ModelTests(unittest.TestCase):
    def test_kernels(self):
        from resample_generate import kernel

        expected = [
            ("box", 0.25, 1.0),
            ("box", 0.5, 0.5),
            ("box", 0.75, 0.0),
            ("bilinear", 0.25, 0.75),
            ("bicubic", 0.5, 0.5625),
            ("bicubic", 1.5, -0.0625),
            ("mitchell", 0.0, 8 / 9),
            ("mitchell", 1.0, 1 / 18),
            ("mitchell", 1.5, -5 / 144),
            ("lanczos3", 0.0, 1.0),
            ("lanczos3", 1.0, 0.0),
            ("lanczos3", 1.5, -4 / (3 * math.pi**2)),
        ]
        for name, t, value in expected:
            with self.subTest(filter=name, t=t):
                self.assertAlmostEqual(value, kernel(name, t), delta=1e-12)
                self.assertAlmostEqual(value, kernel(name, -t), delta=1e-12)

    def test_weights(self):
        from resample_generate import weights

        rows = weights("bilinear", 4, 2)
        self.assertEqual([0, 1], [first for first, _ in rows])
        for got, want in zip([taps for _, taps in rows], [[0.5, 0.375, 0.125], [0.125, 0.375, 0.5]]):
            self.assertEqual(len(want), len(got))
            for a, b in zip(want, got):
                self.assertAlmostEqual(a, b, delta=1e-12)

        for name in ("nearest", "box", "bilinear", "bicubic", "mitchell", "lanczos3"):
            for source, target in ((8, 4), (37, 10), (10, 37), (1, 5), (5, 1)):
                with self.subTest(filter=name, source=source, target=target):
                    rows = weights(name, source, target)
                    self.assertEqual(target, len(rows))
                    for first, taps in rows:
                        self.assertGreaterEqual(first, 0)
                        self.assertLessEqual(first + len(taps), source)
                        self.assertAlmostEqual(1.0, sum(taps), delta=1e-12)


class CorpusTests(unittest.TestCase):
    def test_pin(self):
        import resample_generate
        from generate import GenerateError, file_sha256

        pin = load("source.json")["stb"]
        self.assertEqual(
            "https://raw.githubusercontent.com/nothings/stb_image_resize/"
            "a4f303e34a92d1410d510cbe85a1781ce4b8c9fd/stb_image_resize2.h",
            pin["url"],
        )
        self.assertEqual("9a653683b5fafba0f5c7911d163ede7d92c64dcd1e482407bd8b44aa155925ce", pin["sha256"])
        self.assertIn("MIT", pin["licence"])
        self.assertEqual(pin["url"], resample_generate.STB["url"])
        self.assertEqual(pin["sha256"], resample_generate.STB["sha256"])

        with tempfile.TemporaryDirectory() as work:
            path = os.path.join(work, "other.h")
            with open(path, "wb") as f:
                f.write(b"not the header")
            resample_generate.check_pin(path, file_sha256(path))
            with self.assertRaises(GenerateError) as raised:
                resample_generate.check_pin(path, pin["sha256"])
            self.assertIn(pin["sha256"], str(raised.exception))
            self.assertIn(file_sha256(path), str(raised.exception))

    def test_cases(self):
        require_fetched(self)
        document = load("cases.json")
        self.assertEqual(1, document["schemaVersion"])
        self.assertEqual({"u8": 1, "u16": 257, "f32": 0.004}, document["tolerances"])

        cases = document["cases"]
        ids = [case["id"] for case in cases]
        self.assertEqual(len(ids), len(set(ids)))
        self.assertEqual(6 * 7 * 6 * 2, len(cases))

        excluded = {entry["id"] for entry in document["excluded"]}
        self.assertEqual(len(document["excluded"]), len(excluded))
        for entry in document["excluded"]:
            with self.subTest(excluded=entry.get("id")):
                self.assertEqual({"id", "reason"}, set(entry))
                self.assertIn(entry["id"], ids)
                self.assertTrue(entry["reason"].strip())

        for case in cases:
            with self.subTest(case=case["id"]):
                self.assertEqual(CASE_KEYS, set(case))
                self.assertIn(case["filter"], FILTERS)
                self.assertIsInstance(case["linearLight"], bool)
                channels, size, _ = FORMATS[case["format"]]
                source, target = case["sourceSize"], case["targetSize"]
                self.assertEqual(
                    source["width"] * source["height"] * channels * size,
                    os.path.getsize(os.path.join(CORPUS, case["source"])),
                )
                self.assertTrue(case["source"].startswith("cases/"))
                self.assertTrue(case["expected"].startswith("references/"))
                if case["id"] not in excluded:
                    self.assertEqual(
                        target["width"] * target["height"] * channels * size,
                        os.path.getsize(os.path.join(CORPUS, case["expected"])),
                    )

    def test_floor(self):
        document = load("cases.json")
        excluded = {entry["id"] for entry in document["excluded"]}
        compared = [case for case in document["cases"] if case["id"] not in excluded]
        for name in sorted(FILTERS):
            mine = [case for case in compared if case["filter"] == name]
            for wanted in ("down", "up", "anisotropic"):
                with self.subTest(filter=name, scale=wanted):
                    self.assertTrue(any(scale_class(case) == wanted for case in mine))
            for wanted in ("none", "straight", "premultiplied"):
                with self.subTest(filter=name, alpha=wanted):
                    self.assertTrue(any(FORMATS[case["format"]][2] == wanted for case in mine))

    def test_corpus_is_reproducible(self):
        require_fetched(self)
        import resample_generate
        from generate import FetchError

        with tempfile.TemporaryDirectory() as work:
            out = os.path.join(work, "resample")
            try:
                self.assertEqual(0, resample_generate.main(["--out", out]))
            except FetchError as error:
                self.skipTest(f"the pinned header is neither cached nor reachable: {error}")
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
