import json
import os
import sys
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
CORPUS = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "avif-encode")
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "conformance"))

import avif_generate  # noqa: E402

# AV1 level 2.0's largest width (spec annex A.3); the level boundary case must pass it.
LEVEL_20_MAX_WIDTH = 2048


def manifest():
    with open(os.path.join(CORPUS, "encode.json"), encoding="utf-8") as f:
        return json.load(f)


def source_table():
    """avif_generate.sources() without reading the photograph, which lives in another corpus's Git LFS files."""
    with mock.patch.object(avif_generate, "photo", return_value=(3, 2, [0] * 18)):
        return avif_generate.sources()


class AvifGenerateTests(unittest.TestCase):
    def test_manifest_matches_generator(self):
        data = manifest()
        self.assertEqual(avif_generate.cases(), data["cases"])
        self.assertEqual([f"sources/{name}.png" for name in sorted(source_table())], [f["file"] for f in data["files"]])
        references = sorted(os.listdir(os.path.join(CORPUS, "references")))
        self.assertEqual(sorted(f"{row['id']}.json" for row in data["cases"]), references)

    def test_corpus_shape(self):
        table = source_table()
        cases = manifest()["cases"]

        def sources_of(row):
            return [table[path[len("sources/"):-len(".png")]] for path in row["files"]]

        stills = [(row, sources_of(row)[0]) for row in cases if len(row["files"]) == 1]
        sizes = {(width, height) for _, (width, height, _, _, _) in stills}
        self.assertIn((1, 1), sizes)
        self.assertTrue(any(height == 1 and width > 1 for width, height in sizes), "one row")
        self.assertTrue(any(width % 8 and height % 8 for width, height in sizes), "sides not multiples of 8")
        self.assertTrue(any(width % 64 and height % 64 and width > 64 for width, height in sizes), "sides past 64")
        self.assertTrue(any(width > LEVEL_20_MAX_WIDTH for width, _ in sizes), "above a level boundary")
        channels = {source[2] for _, source in stills}
        self.assertEqual({1, 3, 4}, channels, "gray, colour and alpha sources")
        self.assertTrue(any(source[3] == 16 and source[2] == 1 for _, source in stills), "16-bit gray")
        self.assertTrue(any(source[3] == 16 and source[2] == 3 for _, source in stills), "16-bit colour")
        animations = [row for row in cases if len(row["files"]) == 3]
        self.assertTrue(animations and all("delay_ms" in row for row in animations), "a 3-frame animation")

        self.assertLessEqual({30, 50, 70, 90, 100}, {row.get("quality") for row in cases})
        self.assertEqual({6, 9}, {row["speed"] for row in cases})
        self.assertLessEqual({10, 12}, {row["depth"] for row in cases if "depth" in row})
        self.assertLessEqual({"422", "444"}, {row["layout"] for row in cases if "layout" in row})
        self.assertTrue(any("layout" not in row and len(sources_of(row)) == 1 and sources_of(row)[0][2] == 3
                            for row in cases), "the default 4:2:0 layout")
        self.assertLessEqual({"bt709", "bt2020ncl", "identity"}, {row["matrix"] for row in cases if "matrix" in row})
        self.assertIn("limited", {row.get("range") for row in cases})
        lossless = [sources_of(row)[0][2] for row in cases if row.get("lossless")]
        self.assertLessEqual({1, 3, 4}, set(lossless), "lossless gray, colour and alpha")
        self.assertTrue(any("alpha_quality" in row for row in cases), "a separate alpha quality")

    def test_floor_cases(self):
        ids = {row["id"] for row in manifest()["cases"]}
        for name in avif_generate.FLOOR_SOURCES:
            for speed in (6, 9):
                for quality in avif_generate.QUALITIES:
                    self.assertIn(f"floor-{name}-q{quality}-s{speed}", ids)

    def test_random_rows_are_seeded(self):
        with mock.patch.object(avif_generate, "gradient", return_value=[]):
            first = avif_generate.random_rows(8, 20261211)
            again = avif_generate.random_rows(8, 20261211)
            other = avif_generate.random_rows(8, 1)
        self.assertEqual(first, again)
        self.assertNotEqual(first[0], other[0])
        self.assertEqual(8, len(first[0]))


if __name__ == "__main__":
    unittest.main()
