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
CONFORMANCE_ROOT = os.path.dirname(CORPUS)
REWRITE = os.path.join(CONFORMANCE_ROOT, "metadata-rewrite")
RAW = os.path.join(CONFORMANCE_ROOT, "metadata-raw")
REWRITE_IDS = (
    "jpeg-grow-makernote-canon", "jpeg-grow-makernote-nikon", "jpeg-grow-makernote-sony",
    "jpeg-grow-makernote-fujifilm", "jpeg-grow-makernote-olympus", "jpeg-grow-makernote-panasonic",
    "jpeg-grow-makernote-pentax", "tiff-makernote-shift-to-jpeg", "jpeg-extended-xmp-write", "heic-exif-xmp-icc",
    "avif-still-exif-xmp-icc", "avif-sequence-moov", "heif-zero-length-extent-rewrite", "jxl-lossless-icc-bare",
    "jxl-lossless-icc-box", "jxl-xyb-icc-bare", "jxl-xyb-icc-box", "jxl-bare-add-exif-xmp", "png-exif-xmp-icc",
    "webp-vp8-add-exif", "webp-vp8l-alpha-add-exif", "gif-xmp-icc", "tiff-description", "dng-remove-gps",
    "heic-remove-gps")
RAW_FORMATS = ("DNG", "CR2", "CR3", "NEF", "ARW", "RAF", "ORF", "RW2", "PEF")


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
        self.assertEqual((0, "cc=gcc python3 curl git-lfs perl perl:IO::Uncompress::Brotli=libio-compress-brotli-perl\n"),
                         (result.returncode, result.stdout))


class RewriteCorpus(unittest.TestCase):
    def test_rewrite_coverage(self):
        with open(os.path.join(REWRITE, "encode.json"), encoding="utf-8") as f:
            cases = json.load(f)["cases"]
        by_id = {case["id"]: case for case in cases}
        for case_id in REWRITE_IDS:
            self.assertIn(case_id, by_id)
        for case in cases:
            with self.subTest(case=case["id"]):
                for key in ("edit", "judge", "tags"):
                    self.assertIn(key, case)
                self.assertTrue(SHA256.fullmatch(case["hash"]))
        shift = by_id["tiff-makernote-shift-to-jpeg"]
        self.assertEqual(("blocks-to-jpeg", "jpeg"), (shift["command"], shift["container"]))
        self.assertEqual("inflated", by_id["png-exif-xmp-icc"]["hashMode"])

    def test_raw_corpus_text_committed(self):
        with open(os.path.join(RAW, "source.json"), encoding="utf-8") as f:
            sources = {entry["id"]: entry for entry in json.load(f)["files"]}
        with open(os.path.join(RAW, "cases.json"), encoding="utf-8") as f:
            cases = json.load(f)["cases"]
        by_id = {case["id"]: case for case in cases}
        reads = [case for case in cases if "file" in case]
        for case in reads:
            with self.subTest(case=case["id"]):
                self.assertIn(case["id"], sources)
                self.assertEqual(sources[case["id"]]["sha256"], case["sha256"])
                self.assertTrue(os.path.isfile(os.path.join(RAW, *case["reference"].split("/"))), case["reference"])
        self.assertEqual(set(RAW_FORMATS) | {"JPEG"}, {sources[case["id"]]["format"] for case in reads})
        self.assertLessEqual({"camera-canon-jpeg", "camera-sony-jpeg"}, {case["id"] for case in reads})
        for case_id in ("camera-canon-grow", "camera-sony-grow"):
            self.assertTrue(SHA256.fullmatch(by_id[case_id]["hash"]))
            self.assertTrue(by_id[case_id]["source"].startswith("metadata-raw/cases/"))
            self.assertIn(by_id[case_id]["source"].rsplit("/", 1)[1].rsplit(".", 1)[0], sources)
        tracked = subprocess.run(["git", "ls-files", "--", os.path.join(RAW, "cases")], cwd=ROOT, capture_output=True,
                                 text=True, timeout=60, check=True)
        self.assertEqual("", tracked.stdout)


class ToolCache(unittest.TestCase):
    def test_metadata_tools_creates_a_missing_cache_directory(self):
        """A fresh runner has no ~/.cache/darkraise-conformance; the recipe must create it before staging there."""
        import tempfile
        from unittest import mock
        sys.path.insert(0, CONFORMANCE)
        import generate

        def unpack(_archive, dest):
            tree = os.path.join(dest, "Image-ExifTool")
            os.makedirs(tree)
            with open(os.path.join(tree, "exiftool"), "w", encoding="utf-8") as f:
                f.write("#!/usr/bin/perl\n")
            return tree

        with tempfile.TemporaryDirectory(prefix="metadata-cache-test-") as work:
            cache = os.path.join(work, "absent", "darkraise-conformance")
            with mock.patch.dict(os.environ, {"DARKRAISE_CONFORMANCE_CACHE": cache}), \
                    mock.patch.object(generate, "fetch", return_value="archive"), \
                    mock.patch.object(generate, "unpack_library", side_effect=unpack), \
                    mock.patch.object(generate, "check_exiftool_perl"):
                commands = generate.metadata_tools("exiftool")
            self.assertEqual("perl", commands["exiftool"][0])
            self.assertTrue(os.path.isfile(commands["exiftool"][1]))

    def test_metadata_tools_refuses_a_perl_without_brotli(self):
        """Without IO::Uncompress::Brotli ExifTool reads no brob box, so a generation would differ silently."""
        from unittest import mock
        sys.path.insert(0, CONFORMANCE)
        import generate

        missing = subprocess.CompletedProcess([], 2, b"", b"Can't locate IO/Uncompress/Brotli.pm")
        with mock.patch.object(generate.subprocess, "run", return_value=missing):
            with self.assertRaisesRegex(generate.GenerateError, "IO::Uncompress::Brotli"):
                generate.metadata_tools("exiftool")


if __name__ == "__main__":
    unittest.main()
