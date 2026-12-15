import contextlib
import hashlib
import io
import json
import os
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
CORPUS = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "fonts")
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "conformance"))

import fonts_generate  # noqa: E402
import generate  # noqa: E402


class RegistrationTests(unittest.TestCase):
    def test_fonts_is_a_values_corpus(self):
        spec = generate.FORMATS["fonts"]
        self.assertEqual(("values", "fonts_generate.py"), (spec["kind"], spec["generator"]))
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            self.assertEqual(0, generate.main(["fonts", "--tools"]))
        self.assertEqual("cc=gcc python3 curl git-lfs c++ make\n", out.getvalue())

    def test_w3c_list_pins_each_page_and_font(self):
        with open(fonts_generate.W3C_LIST, encoding="utf-8") as f:
            w3c = json.load(f)
        for key, extension in (("woff1", ".woff"), ("woff2", ".woff2")):
            suite = w3c[key]
            self.assertRegex(suite["commit"], r"^[0-9a-f]{40}$")
            names = [name for name, _ in suite["files"]]
            self.assertEqual(len(names), len(set(names)))
            self.assertTrue(all(name.endswith((".xht", extension)) for name in names), key)
            self.assertTrue(all(len(blob) == 40 for _, blob in suite["files"]), key)

    def test_committed_corpus_matches_the_pins(self):
        with open(os.path.join(CORPUS, "source.json"), encoding="utf-8") as f:
            source = json.load(f)
        pins = {font["id"]: font["sha256"] for font in source["fonts"]}
        self.assertEqual({key: pin[2] for key, pin in fonts_generate.FONTS.items()}, pins)
        self.assertEqual(fonts_generate.PINS["fonttools"]["version"], source["reference"]["fonttools"]["version"])
        self.assertLessEqual(source["bytes"], source["byteBudget"])


class HelperTests(unittest.TestCase):
    def test_git_blob_hash(self):
        # git hash-object of "hello\n".
        self.assertEqual("ce013625030ba8dba906f756967f9e9ca394464a", fonts_generate.git_blob_sha1(b"hello\n"))

    def test_number_keeps_integers_and_rounds_fractions(self):
        self.assertEqual([3, 3, 0.5, 0.333333, True], [fonts_generate.number(v) for v in (3, 3.0, 0.5, 1 / 3, True)])

    def test_control_box_covers_every_point(self):
        ops = ["M", 0, 0, "Q", 50, 100, 100, 0, "C", -10, 5, 20, 30, 40, -20, "Z"]
        self.assertEqual([-10, -20, 100, 100], fonts_generate.control_box(ops))
        self.assertIsNone(fonts_generate.control_box([]))

    def test_compose_matrix_applies_inner_then_outer(self):
        self.assertEqual([0.001, 0, 0, 0.001, 0, 0],
                         fonts_generate.compose_matrix([0.001, 0, 0, 0.001, 0, 0], [1, 0, 0, 1, 0, 0]))
        self.assertEqual([2, 0, 0, 3, 12, 33], fonts_generate.compose_matrix([1, 0, 0, 1, 5, 10], [2, 0, 0, 3, 2, 3]))


class FreeTypeComparisonTests(unittest.TestCase):
    def test_closing_line_to_the_start_is_dropped(self):
        freetype = fonts_generate.parse_freetype("M 0 0 L 10 0 L 10 10 L 0 0 Z")
        fonttools = ["M", 0, 0, "L", 10, 0, "L", 10, 10, "Z"]
        self.assertTrue(fonts_generate.outlines_agree(fonts_generate.normalize_closing(fonttools),
                                                      fonts_generate.normalize_closing(freetype), 1 / 1024))

    def test_contours_agree_in_any_order(self):
        a = fonts_generate.normalize_closing(["M", 0, 0, "L", 1, 0, "Z", "M", 5, 5, "L", 6, 5, "Z"])
        b = fonts_generate.normalize_closing(fonts_generate.parse_freetype("M 5 5 L 6 5 Z M 0 0 L 1 0 Z"))
        self.assertTrue(fonts_generate.outlines_agree(a, b, 0))

    def test_a_difference_beyond_the_tolerance_disagrees(self):
        a = fonts_generate.normalize_closing(["M", 0, 0, "L", 1.002, 0, "Z"])
        b = fonts_generate.normalize_closing(fonts_generate.parse_freetype("M 0 0 L 1 0 Z"))
        self.assertFalse(fonts_generate.outlines_agree(a, b, 1 / 1024))
        self.assertTrue(fonts_generate.outlines_agree(a, b, 1 / 64))

    def test_segment_kinds_must_match(self):
        a = fonts_generate.normalize_closing(["M", 0, 0, "Q", 5, 5, 10, 0, "Z"])
        b = fonts_generate.normalize_closing(fonts_generate.parse_freetype("M 0 0 C 5 5 5 5 10 0 Z"))
        self.assertFalse(fonts_generate.outlines_agree(a, b, 1))

    def test_type1_glyph_order_moves_notdef_first(self):
        self.assertEqual([".notdef", "A", "space", "B"],
                         fonts_generate.type1_glyph_order({"space": 0, "A": 1, ".notdef": 2, "B": 3}))


if __name__ == "__main__":
    unittest.main()
