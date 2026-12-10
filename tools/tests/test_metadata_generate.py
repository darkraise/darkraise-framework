"""The committed metadata read corpus (conformance/metadata), written by tools/conformance/metadata_generate.py."""

import hashlib
import json
import os
import re
import subprocess
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
CONFORMANCE = os.path.join(os.path.dirname(HERE), "conformance")
CORPUS = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "metadata")
MAX_CORPUS_BYTES = 8 * 1024 * 1024
LFS_POINTER_PREFIX = b"version https://git-lfs.github.com/spec/v1"
CONTAINERS = ("jpeg", "png", "webp", "gif", "tiff", "heif", "avif", "jxl", "cr3", "raf")
XYB_CASES = ("jxl-box-xyb", "jxl-jxlp-header")
REQUIRED_IDS = (
    "iptc-digest-match", "iptc-digest-mismatch", "iptc-no-digest-xmp", "iptc-only", "heic-irot-disagree",
    "heif-zero-length-extent", "avif-major-mif1", "heif-major-msf1", "jpeg-mpf-two-images", "jpeg-extended-xmp",
    "png-cicp", "png-raw-profiles", "dng-original-raw", "bigtiff-tile-tables", "tiff-xmp-over-cap", "rw2-trimmed",
    "orf-trimmed", "jxl-brob", "jxl-lz77-icc", "jxl-jxlp-header", "jxl-bare-lossless", "jxl-box-xyb",
    "makernote-canon", "makernote-nikon", "makernote-sony", "makernote-fujifilm", "makernote-olympus",
    "makernote-panasonic", "makernote-pentax")
SHA256 = re.compile(r"[0-9a-f]{64}")


def load(name):
    with open(os.path.join(CORPUS, name), encoding="utf-8") as f:
        return json.load(f)


class CommittedCorpus(unittest.TestCase):
    def setUp(self):
        self.cases = load("cases.json")["cases"]
        self.by_id = {case["id"]: case for case in self.cases}

    def test_cases_schema(self):
        source = load("source.json")
        ids = [case["id"] for case in self.cases]
        self.assertEqual(sorted(set(ids)), ids, "ids are sorted and unique")
        for case in self.cases:
            with self.subTest(case=case["id"]):
                for key in ("id", "file", "container", "tags", "expected", "mwg"):
                    self.assertIn(key, case)
                self.assertIn(case["container"], CONTAINERS)
                self.assertEqual(sorted(case["expected"]), case["tags"])
                path = os.path.join(CORPUS, *case["file"].split("/"))
                self.assertTrue(os.path.isfile(path), case["file"])
                with open(path, "rb") as f:
                    data = f.read()
                if data.startswith(LFS_POINTER_PREFIX):
                    self.skipTest("the corpus is not fetched from Git LFS")
                self.assertEqual(source["files"][case["file"]], hashlib.sha256(data).hexdigest())
                if case["container"] in ("heif", "avif"):
                    self.assertIn(case["orientation"], range(1, 9))
                if case["container"] == "jxl" and not case["id"].startswith("bad-"):
                    jxl = case["jxl"]
                    self.assertIn(jxl["orientation"], range(1, 9))
                    if case["id"] in XYB_CASES:
                        self.assertIsNone(jxl["firstFrameOffset"])
                    else:
                        self.assertIsInstance(jxl["firstFrameOffset"], int)
                        self.assertGreater(jxl["firstFrameOffset"], 0)
                    self.assertTrue(jxl["iccSha256"] is None or SHA256.fullmatch(jxl["iccSha256"]))
        for name, entry in source["inputs"].items():
            with self.subTest(input=name):
                with open(os.path.join(CORPUS, *entry["file"].split("/")), "rb") as f:
                    self.assertEqual(entry["sha256"], hashlib.sha256(f.read()).hexdigest())
        total = sum(os.path.getsize(os.path.join(root, name)) for root, _, names in os.walk(CORPUS) for name in names)
        self.assertLessEqual(total, MAX_CORPUS_BYTES)

    def test_coverage(self):
        self.assertEqual(set(CONTAINERS), {case["container"] for case in self.cases})
        for case_id in REQUIRED_IDS:
            self.assertIn(case_id, self.by_id)
        for case in self.cases:
            case_id = case["id"]
            if case_id.startswith("bad-") and not case_id.endswith("-strict"):
                with self.subTest(case=case_id):
                    self.assertEqual("lenient", case["mode"])
                    self.assertTrue(case.get("warnings") or case.get("exception"))
                    strict = self.by_id[case_id + "-strict"]
                    self.assertEqual(("strict", case["file"]), (strict["mode"], strict["file"]))
                    self.assertTrue(strict["exception"])
            if case_id.startswith("limit-"):
                with self.subTest(case=case_id):
                    self.assertTrue(case["limits"])
        rotation = self.by_id["heic-irot-disagree"]["expected"]["QuickTime:Rotation"]
        self.assertNotEqual(0, rotation["num"], "heif-enc wrote irot rather than rotating the pixels")
        self.assertEqual(6, self.by_id["heic-irot-disagree"]["orientation"])

    def test_format_is_registered(self):
        command = [sys.executable, os.path.join(CONFORMANCE, "generate.py"), "metadata", "--tools"]
        result = subprocess.run(command, capture_output=True, text=True, timeout=60)
        self.assertEqual((0, "cc=gcc python3 curl git-lfs perl\n"), (result.returncode, result.stdout))


if __name__ == "__main__":
    unittest.main()
