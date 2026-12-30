"""The tools of the makers' raw corpora: a cut's ranges, the patches of a TIFF, the camera table's check, the guard of a
nightly file's form, and the packing of the fuzz seeds."""

import contextlib
import io
import json
import os
import struct
import sys
import tempfile
import unittest
from unittest import mock

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path[:0] = [os.path.join(TOOLS, "conformance"), os.path.join(TOOLS, "fuzz")]

import generate  # noqa: E402
import raw_vendor_cameras  # noqa: E402
import raw_vendor_cut  # noqa: E402
import raw_vendor_full  # noqa: E402
import raw_vendor_seeds  # noqa: E402
import raw_vendor_tiff  # noqa: E402

CORPORA = os.path.join(os.path.dirname(TOOLS), "tests", "assets", "verification", "conformance")
PARTS = generate.RAW_VENDOR_PARTS


class CutTests(unittest.TestCase):
    def test_ranges_leave_out_what_is_dropped_and_not_kept(self):
        gap = raw_vendor_cut.GAP
        cut = raw_vendor_cut.Cut(bytearray(20 * gap))
        cut.drop(2 * gap, 16 * gap)
        cut.keep(8 * gap, 2 * gap)

        self.assertEqual([(0, 2 * gap), (8 * gap, 2 * gap), (18 * gap, 2 * gap)], cut.ranges())

    def test_ranges_a_gap_apart_are_one_and_none_passes_the_end(self):
        gap = raw_vendor_cut.GAP
        cut = raw_vendor_cut.Cut(bytearray(10 * gap))
        cut.drop(gap, gap)
        cut.drop(9 * gap, 5 * gap)

        self.assertEqual([(0, 9 * gap)], cut.ranges())


class TiffTests(unittest.TestCase):
    def test_a_patch_keeps_the_type_of_its_entry(self):
        data = bytearray(b"MM\0*" + struct.pack(">IHHHIHHHHIII", 8, 2, 256, 3, 1, 4000, 0, 257, 4, 1, 3000, 0))
        tiff = raw_vendor_tiff.Tiff(data)
        entries = tiff.every_directory()[0]
        self.assertEqual([[4000], [3000]], [list(tiff.values(entries[tag])) for tag in (256, 257)])

        tiff.patch(entries[256], 64)
        tiff.patch(entries[257], 32)

        self.assertEqual(struct.pack(">HHIHHHHII", 256, 3, 1, 64, 0, 257, 4, 1, 32), bytes(data[10:34]))


class CameraTableTests(unittest.TestCase):
    def run_check(self, path, text):
        with mock.patch.object(raw_vendor_cameras, "files", lambda: {path: (text, 1)}), \
                mock.patch.object(sys, "argv", ["raw_vendor_cameras.py", "--check"]), \
                contextlib.redirect_stdout(io.StringIO()) as out:
            return raw_vendor_cameras.main(), out.getvalue()

    def test_check_tells_a_table_that_the_sources_do_not_give(self):
        with tempfile.TemporaryDirectory() as folder:
            path = os.path.join(folder, "table.cs")
            self.assertEqual(1, self.run_check(path, "one")[0])
            with open(path, "w", encoding="utf-8") as f:
                f.write("one")
            self.assertEqual((0, ""), self.run_check(path, "one"))
            code, out = self.run_check(path, "two")
            self.assertEqual(1, code)
            self.assertIn("is not what the pinned sources give", out)


class NightlyTests(unittest.TestCase):
    ENTRY = {"id": "x", "expect": {"decoder": "a()", "bits": 14}}

    def test_a_file_of_another_form_stops_the_recording(self):
        raw_vendor_full.check_expected(self.ENTRY, {"decoder": "a()", "bits": 14, "black": 0})
        for facts in ({"decoder": "a()", "bits": 12}, {"decoder": "b()", "bits": 14}, None):
            with self.assertRaisesRegex(generate.GenerateError, "x: .* source.json expects"):
                raw_vendor_full.check_expected(self.ENTRY, facts)

    def test_every_file_is_pinned_and_recorded(self):
        files, cases = raw_vendor_full.load()["files"], raw_vendor_full.load("cases.json")["cases"]
        self.assertEqual([entry["id"] for entry in files], [case["id"] for case in cases])
        self.assertTrue(all(entry["licence"] == "CC0-1.0" and len(entry["sha256"]) == 64 for entry in files))
        self.assertEqual({entry["id"] for entry in files if entry.get("refuse")},
                         {case["id"] for case in cases if case.get("outcome") == "refuse"})


class SeedTests(unittest.TestCase):
    def test_a_seed_is_the_length_the_ranges_and_the_bytes(self):
        self.assertEqual(b"KEPT" + bytes.fromhex("00020000 0200 00000000 02000000 00010000 01000000") + b"abc",
                         raw_vendor_seeds.pack(512, [[0, 2], [256, 1]], b"abc"))

    def test_every_cut_is_a_seed_of_one_target(self):
        with tempfile.TemporaryDirectory() as folder:
            expected = []
            for part in PARTS:
                name = f"raw-vendor-{part}"
                with open(os.path.join(CORPORA, name, "cases.json"), encoding="utf-8") as f:
                    cases = json.load(f)["cases"]
                expected += [case["id"] for case in cases]
                small = [{**case, "ranges": [[0, 1]]} for case in cases]
                for case in small:
                    path = os.path.join(folder, name, case["file"])
                    os.makedirs(os.path.dirname(path), exist_ok=True)
                    with open(path, "wb") as f:
                        f.write(b"x")
                with open(os.path.join(folder, name, "cases.json"), "w", encoding="utf-8") as f:
                    json.dump({"cases": small}, f)

            found = [name for target in raw_vendor_seeds.TARGETS for name, _ in raw_vendor_seeds.seeds(target, folder)]

        self.assertEqual(sorted(expected), sorted(found))


if __name__ == "__main__":
    unittest.main()
