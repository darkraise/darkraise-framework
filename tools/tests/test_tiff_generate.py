"""tools/conformance/tiff_generate.py: sample packing, the directory editor, the 24-bit float layout, the case
list's rules and the exception a refusal names. The cases themselves are checked against libtiff when the corpus is generated."""

import os
import struct
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "conformance"))

import tiff_generate as g  # noqa: E402


def classic(entries, big_endian=False):
    """A classic TIFF of one directory of SHORT entries ({tag: value}) and a next pointer of 0."""
    e = ">" if big_endian else "<"
    data = (b"MM" if big_endian else b"II") + struct.pack(e + "HI", 42, 8) + struct.pack(e + "H", len(entries))
    for tag in sorted(entries):
        data += struct.pack(e + "HHIH", tag, 3, 1, entries[tag]) + b"\0\0"
    return data + struct.pack(e + "I", 0)


class PackTests(unittest.TestCase):
    def test_low_depths_pack_most_significant_bit_first_and_pad_each_row(self):
        bits = g.pack(3, 2, 1, 1, lambda x, y, c: (x + y) & 1)
        self.assertEqual(bits, bytes([0b01000000, 0b10100000]))
        twelve = g.pack(2, 1, 1, 12, lambda x, y, c: (0xABC, 0x123)[x])
        self.assertEqual(twelve, bytes([0xAB, 0xC1, 0x23]))

    def test_whole_byte_depths_are_little_endian_and_planes_follow_each_other(self):
        self.assertEqual(g.pack(1, 1, 2, 16, lambda x, y, c: 0x0102 + c), bytes([2, 1, 3, 1]))
        self.assertEqual(g.pack(2, 1, 2, 8, lambda x, y, c: 10 * c + x, planar=True), bytes([0, 1, 10, 11]))


class FloatTests(unittest.TestCase):
    def test_24_bit_floats_have_a_bias_of_63(self):
        self.assertEqual(g.encode_float(1.0, 24), 0x3F0000)
        self.assertEqual(g.encode_float(2.0, 24), 0x400000)
        self.assertEqual(g.encode_float(-1.5, 24), 0xBF8000)
        self.assertEqual(g.encode_float(1.0, 16), 0x3C00)

    def test_unit_floats_are_exact_complements(self):
        sample = g.float_pattern(1, 16, 9, 9, unit=True)
        for x in range(9):
            value = struct.unpack("<e", struct.pack("<H", sample(x, 3, 0)))[0]
            self.assertTrue(0.0 <= value <= 1.0)
            self.assertEqual((value * 1024) % 1, 0)


class TiffEditTests(unittest.TestCase):
    def test_an_edit_sets_and_drops_tags_and_keeps_the_rest(self):
        for big_endian in (False, True):
            tiff = g.Tiff(classic({256: 7, 257: 5, 259: 1}, big_endian))
            tiff.edit(0, {259: g.short(5), 317: g.short(2)}, remove=(257,))
            entries = tiff.entries(0)
            self.assertEqual(sorted(entries), [256, 259, 317])
            self.assertEqual(tiff.values(0, 256), [7])
            self.assertEqual(tiff.values(0, 259), [5])
            self.assertEqual(tiff.values(0, 317), [2])

    def test_out_of_line_values_and_the_next_pointer(self):
        tiff = g.Tiff(classic({258: 8}))
        tiff.edit(0, {258: g.short(8, 8, 4)})
        self.assertEqual(tiff.values(0, 258), [8, 8, 4])
        tiff.set_next(0, 12345)
        offset = tiff.directories()[0][0]
        self.assertEqual(struct.unpack_from("<I", tiff.data, offset + 2 + 12)[0], 12345)


class MatrixTests(unittest.TestCase):
    def test_ids_are_unique_and_refusals_are_named_so(self):
        cases = g.matrix()
        ids = [case.id for case in cases]
        self.assertEqual(len(ids), len(set(ids)))
        for case in cases:
            self.assertEqual(case.id, case.id.lower())
            self.assertEqual(case.outcome == "refuse", case.id.startswith("refuse-"), case.id)

    def test_damaged_cases_expect_their_warning_and_clean_ones_none(self):
        for case in g.matrix():
            expected = {"fax": [g.FAX_DAMAGED], "jpeg": [g.JPEG_DAMAGED], "directory": [g.DIRECTORY_DAMAGED],
                        None: []}[case.damage]
            self.assertEqual(case.warnings, expected if case.outcome == "decode" else [], case.id)

    def test_every_rgba_class_has_a_case(self):
        classes = {case.rgba for case in g.matrix() if case.rgba}
        self.assertEqual(classes, set(g.RGBA_CLASSES))

    def test_a_refusal_names_the_codec_s_exception_except_a_damaged_jpeg_segment(self):
        named = {case.id: g.refusal_exception(case.groups) for case in g.matrix() if case.outcome == "refuse"}
        self.assertEqual(named["refuse-cut-lzw"], "MalformedFileException")
        self.assertEqual(named["refuse-strip-past-end"], "MalformedFileException")
        self.assertEqual(named["refuse-compression-old-jpeg"], "UnsupportedFormatException")
        self.assertEqual(named["refuse-bits-per-channel"], "UnsupportedFormatException")
        self.assertIsNone(named["refuse-jpeg-tall-frame"])
        self.assertEqual(g.refusal_exception(["public-libtiff"]), "UnsupportedFormatException")


if __name__ == "__main__":
    unittest.main()
