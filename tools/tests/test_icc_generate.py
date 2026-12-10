import filecmp
import hashlib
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


LFS_POINTER = b"version https://git-lfs.github.com/spec/v1"


def require_fetched(test, relative="cases/profiles/cmyk-lut16.icc"):
    """Skips a test that reads the corpus's Git LFS files when they are pointers (an unfetched checkout)."""
    with open(os.path.join(CORPUS, *relative.split("/")), "rb") as f:
        if f.read(len(LFS_POINTER)) == LFS_POINTER:
            test.skipTest(f"{relative} of conformance.icc is not fetched")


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
        require_fetched(self)
        document = load("cases.json")
        self.assertEqual(1, document["schemaVersion"])
        self.assertEqual(
            {"precise": {"u16": 32, "f32": 0.0005}, "matrix": {"u8": 1, "u16": 257}, "fast8": {"u8": 2},
             "fast8:tableTarget": {"u8": 14}, "fast8:labSource": {"u8": 4}, "fast8:tableSource": {"u8": 7},
             "fast8:absoluteWhitePoint": {"u8": 4}},
            document["tolerances"],
        )
        # The eight 16-bit matrix cases of ruling 19-2, each with the one reason.
        self.assertEqual(
            sorted(f"compact-srgb-v4-to-builtin-adobe-rgb-{intent}-{bpc}" for intent in INTENTS for bpc in ("bpc0", "bpc1")),
            sorted(entry["id"] for entry in document["excluded"]),
        )
        self.assertEqual(1, len({entry["reason"] for entry in document["excluded"]}))

        expected_ids = [f"slice-cmyk-lut16-{intent}-{bpc}" for intent in INTENTS for bpc in ("bpc0", "bpc1")]
        expected_ids += [f"slice-cmyk-lut16-{intent}-bpc1-fast8" for intent in INTENTS]
        cases = {case["id"]: case for case in document["cases"] if case["id"].startswith("slice-")}
        self.assertEqual(sorted(expected_ids), sorted(cases))
        # The slice's cases come first in the document.
        self.assertTrue(all(case["id"].startswith("slice-") for case in document["cases"][: len(expected_ids)]))

        for case_id, case in cases.items():
            with self.subTest(case=case_id):
                self.assertEqual(CASE_KEYS | ({"fast8Class"} if case_id.endswith("-fast8") else set()), set(case))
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
        self.assertEqual(8, sum(name.startswith("slice-") for name in os.listdir(os.path.join(CORPUS, "references"))))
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
        require_fetched(self)
        import icc_generate
        from generate import FetchError

        with tempfile.TemporaryDirectory() as work:
            out = os.path.join(work, "icc")
            try:
                self.assertEqual(0, icc_generate.main(["--slice", "--out", out]))
            except FetchError as error:
                self.skipTest(f"the pinned archive is neither cached nor reachable: {error}")
            written = files_of(out)
            self.assertEqual(13, len(written))
            # The two documents of a slice name the slice alone; every other file is the corpus's own.
            shared = [name for name in written if name not in ("cases.json", "source.json")]
            match, mismatch, errors = filecmp.cmpfiles(CORPUS, out, shared, shallow=False)
            self.assertEqual(([], []), (mismatch, errors))
            self.assertEqual(shared, sorted(match))


def files_of(root):
    return sorted(
        os.path.relpath(os.path.join(directory, name), root).replace(os.sep, "/")
        for directory, _, names in os.walk(root)
        for name in names
    )


def tags_of(profile):
    count = struct.unpack_from(">I", profile, 128)[0]
    return {profile[132 + i * 12 : 136 + i * 12].decode("ascii"): struct.unpack_from(">II", profile, 136 + i * 12)
            for i in range(count)}


# Source kind -> the profile of that kind, the tag that shows it and the tag's type signature.
SOURCE_KINDS = {
    "v2 RGB matrix with gamma": ("rgb-v2-gamma", "rTRC", b"curv"),
    "v2 RGB matrix with a sampled curve": ("rgb-v2-sampled", "rTRC", b"curv"),
    "v4 RGB matrix, parametric type 0": ("rgb-v4-para0", "rTRC", b"para"),
    "v4 RGB matrix, parametric type 1": ("rgb-v4-para1", "rTRC", b"para"),
    "v4 RGB matrix, parametric type 2": ("rgb-v4-para2", "rTRC", b"para"),
    "v4 RGB matrix, parametric type 3": ("rgb-v4-para3", "rTRC", b"para"),
    "v4 RGB matrix, parametric type 4": ("rgb-v4-para4", "rTRC", b"para"),
    "gray": ("gray-v2", "kTRC", b"curv"),
    "Lab v2": ("lab-v2", "A2B0", b"mft2"),
    "Lab v4": ("lab-v4", "A2B0", b"mAB "),
    "RGB table, lut8": ("rgb-lut8", "A2B0", b"mft1"),
    "RGB table, lut16": ("rgb-lut16", "A2B0", b"mft2"),
    "RGB table, lutAToB": ("rgb-lutab", "A2B0", b"mAB "),
    "CMYK table, lut8": ("cmyk-lut8", "A2B0", b"mft1"),
    "CMYK table, lut16": ("cmyk-lut16", "B2A0", b"mft2"),
    "CMYK table, lutBToA": ("cmyk-lutab", "B2A0", b"mBA "),
    "ICC sRGB2014": ("icc-srgb2014", "rTRC", b"curv"),
    "ICC sRGB v4 preference": ("icc-srgb-v4-preference", "A2B0", b"mAB "),
    "Compact-ICC-Profiles": ("compact-srgb-v4", "rTRC", b"para"),
    "built-in sRGB": ("builtin-srgb", "rTRC", b"para"),
    "built-in Adobe RGB": ("builtin-adobe-rgb", "rTRC", b"para"),
    "built-in Display P3": ("builtin-display-p3", "rTRC", b"para"),
    "built-in Lab D50": ("builtin-lab-d50", "A2B0", b"mAB "),
}
COMBINATIONS = {(intent, bpc) for intent in INTENTS.values() for bpc in (False, True)}


class CorpusTests(unittest.TestCase):
    def profile(self, relative):
        with open(os.path.join(CORPUS, *relative.split("/")), "rb") as f:
            return f.read()

    def test_corpus_shape(self):
        require_fetched(self)
        document = load("cases.json")
        cases = document["cases"]
        self.assertEqual(len(cases), len({case["id"] for case in cases}))
        for case in cases:
            self.assertEqual(CASE_KEYS, set(case) - {"fast8Class"}, case["id"])
            if "fast8Class" in case:
                self.assertEqual("fast8", case["path"], case["id"])
                self.assertIn(f"fast8:{case['fast8Class']}", document["tolerances"], case["id"])
            for key in ("source", "target", "samples", "expected"):
                self.assertTrue(os.path.isfile(os.path.join(CORPUS, *case[key].split("/"))), f"{case['id']}: {case[key]}")

        by_source = {}
        for case in cases:
            by_source.setdefault(case["source"], set()).add((case["intent"], case["bpc"]))
        for kind, (stem, tag, signature) in SOURCE_KINDS.items():
            with self.subTest(kind=kind):
                name = f"cases/profiles/{stem}.icc"
                self.assertEqual(COMBINATIONS, by_source.get(name), f"{kind}: no case at every intent with and without bpc")
                profile = self.profile(name)
                offset, _ = tags_of(profile)[tag]
                self.assertEqual(signature, profile[offset : offset + 4])
        for number in range(5):
            profile = self.profile(f"cases/profiles/rgb-v4-para{number}.icc")
            offset, _ = tags_of(profile)["rTRC"]
            self.assertEqual(number, struct.unpack_from(">H", profile, offset + 8)[0])
        # A sampled curve holds more than the one entry of a gamma.
        sampled = self.profile("cases/profiles/rgb-v2-sampled.icc")
        self.assertGreater(struct.unpack_from(">I", sampled, tags_of(sampled)["rTRC"][0] + 8)[0], 1)
        for stem, version in (("rgb-v2-gamma", 2), ("rgb-v4-para0", 4), ("lab-v2", 2), ("lab-v4", 4)):
            self.assertEqual(version, self.profile(f"cases/profiles/{stem}.icc")[8], stem)
        for stem in ("lab-v2", "lab-v4", "xyz"):
            self.assertEqual(b"spac", self.profile(f"cases/profiles/{stem}.icc")[12:16], stem)

        depths = {(case["path"], case["sourceFormat"][-2:].lstrip("abky")) for case in cases}
        self.assertEqual({("precise", "16"), ("precise", "32"), ("matrix", "16"), ("matrix", "8"), ("fast8", "8")}, depths)

        def spaces(case):
            return tuple(self.profile(case[side])[16:20] for side in ("source", "target"))

        pairs = {spaces(case) for case in cases}
        for pair in ((b"RGB ", b"CMYK"), (b"CMYK", b"RGB "), (b"RGB ", b"GRAY")):
            self.assertIn(pair, pairs)

        source = load("source.json")
        public = {entry["file"]: entry for entry in source["public"]}
        self.assertEqual({"icc", "compact-icc-profiles"}, {entry["set"] for entry in public.values()})
        for name, entry in public.items():
            with self.subTest(public=name):
                self.assertRegex(entry["url"], r"\Ahttps://")
                self.assertTrue(entry["licence"])
                self.assertEqual(entry["sha256"], hashlib.sha256(self.profile(name)).hexdigest())
        for name in ("cases/profiles/icc-srgb2014.icc", "cases/profiles/icc-srgb-v4-preference.icc"):
            self.assertIn(name, public)
        self.assertEqual({name for name in by_source if "/icc-" in name or "/compact-" in name}, set(public))

        malformed = {os.path.basename(entry["file"]): entry["exception"] for entry in document["malformed"]}
        for needed in ("truncated-header.icc", "offset-past-end.icc", "oversized-grid.icc", "wrong-channel-count.icc",
                       "abstract-lab.icc"):
            self.assertIn(needed, malformed)
        self.assertEqual("UnsupportedFormatException", malformed["abstract-lab.icc"])
        self.assertEqual(b"abst", self.profile("cases/malformed/abstract-lab.icc")[12:16])
        for entry in document["malformed"]:
            self.assertIn(entry["exception"],
                          ("MalformedFileException", "UnsupportedFormatException", "ImageLimitExceededException"))
            self.assertTrue(os.path.isfile(os.path.join(CORPUS, *entry["file"].split("/"))), entry["file"])

        listed = {case[key] for case in cases for key in ("source", "target", "samples", "expected")}
        listed |= {entry["file"] for entry in document["malformed"]} | {"cases.json", "source.json"}
        self.assertEqual(sorted(listed), files_of(CORPUS))

    def test_corpus_is_reproducible(self):
        require_fetched(self)
        import icc_generate
        from generate import FetchError

        with tempfile.TemporaryDirectory() as work:
            out = os.path.join(work, "icc")
            try:
                self.assertEqual(0, icc_generate.main(["--out", out]))
            except FetchError as error:
                self.skipTest(f"a pinned file is neither cached nor reachable: {error}")
            committed = files_of(CORPUS)
            self.assertEqual(committed, files_of(out))
            match, mismatch, errors = filecmp.cmpfiles(CORPUS, out, committed, shallow=False)
            self.assertEqual(([], []), (mismatch, errors))
            self.assertEqual(committed, sorted(match))


if __name__ == "__main__":
    unittest.main()
