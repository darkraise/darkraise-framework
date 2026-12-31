import json
import os
import shutil
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "unicode"))

import generate  # noqa: E402


class InputTests(unittest.TestCase):
    def test_every_input_matches_its_pin(self):
        pins = generate.load_pins()
        paths = [entry["path"] for entry in pins["files"]]
        self.assertEqual(len(paths), len(set(paths)))
        self.assertEqual(19, sum(1 for p in paths if p.startswith("ucd/") and p != "ucd/license.txt"))
        self.assertEqual(4, sum(1 for p in paths if p.startswith("ms-use/")))
        self.assertEqual("16.0.0", pins["unicode"])
        for entry in pins["files"]:
            self.assertRegex(entry["sha256"], r"^[0-9a-f]{64}$")
            self.assertEqual(entry["sha256"], generate.sha256_of(os.path.join(generate.HERE, entry["path"])), entry["path"])
        generate.check_inputs(pins)

    def test_a_changed_input_stops_the_generator(self):
        work = tempfile.mkdtemp()
        try:
            shutil.copy(generate.INPUTS, os.path.join(work, "inputs.json"))
            for entry in generate.load_pins()["files"]:
                target = os.path.join(work, entry["path"])
                os.makedirs(os.path.dirname(target), exist_ok=True)
                shutil.copy(os.path.join(generate.HERE, entry["path"]), target)
            with open(os.path.join(work, "ucd", "Blocks.txt"), "a", encoding="utf-8") as f:
                f.write("\n")
            saved = generate.HERE
            generate.HERE = work
            try:
                with self.assertRaisesRegex(generate.GenerateError, "Blocks.txt differs from its pin"):
                    generate.check_inputs(generate.load_pins())
            finally:
                generate.HERE = saved
        finally:
            shutil.rmtree(work, ignore_errors=True)


class PackedRangeTests(unittest.TestCase):
    def test_ranges_are_gaps_and_lengths(self):
        flags = bytearray(generate.MAX)
        for start, end in ((0, 0), (2, 131), (0x10FF00, generate.MAX - 1)):
            flags[start:end + 1] = b"\x01" * (end - start + 1)
        gap = 0x10FF00 - 132
        self.assertEqual(
            bytes([0, 0, 1, 0x81, 1, gap & 0x7F | 0x80, gap >> 7 & 0x7F | 0x80, gap >> 14, 0xFF, 1]),
            bytes(generate.packed_ranges(flags)))
        self.assertEqual(b"", bytes(generate.packed_ranges(bytearray(generate.MAX))))


class OutputTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.model = generate.build()
        cls.files = generate.outputs(cls.model)

    def test_the_committed_tables_are_the_generator_s_output(self):
        self.assertEqual(20, len(self.files))
        for relative, text in self.files.items():
            path = os.path.join(ROOT, relative)
            self.assertTrue(os.path.isfile(path), f"{relative} is not committed")
            with open(path, encoding="utf-8", newline="") as f:
                self.assertEqual(text, f.read(), f"{relative} differs from the generator's output")
        committed = {f"{generate.DATA_DIR}/{name}" for name in os.listdir(os.path.join(ROOT, generate.DATA_DIR))}
        self.assertEqual(committed, {r for r in self.files if r.startswith(generate.DATA_DIR + "/")})

    def test_each_trie_gives_back_its_values(self):
        for name, (trie, _) in self.model["tries"].items():
            for code in list(range(0, generate.MAX, 997)) + [0x10FFFF, 0xAC00, 0x1F600]:
                self.assertEqual(trie.values[code], trie.lookup(code), f"{name} at U+{code:04X}")

    def test_the_tables_fit_the_budget(self):
        total = sum(trie.bytes for trie, _ in self.model["tries"].values())
        self.assertLessEqual(total, 256 * 1024)

    def test_the_arabic_tables_hold_harfbuzz_s_values(self):
        # Values of HarfBuzz 11.4.5's hb-ot-shaper-arabic-table.hh, which the generator equalled in full when checked.
        joining = self.model["tries"]["ArabicJoiningTable"][0]
        self.assertEqual([2, 3, 4, 5, 8, 8, 3, 3],
                         [joining.lookup(u) for u in (0x0627, 0x0628, 0x0710, 0x0715, 0x064B, 0x0041, 0x200D, 0x1820)])
        arabic = self.model["arabic"]
        self.assertEqual((0x0621, 0x06D3), (arabic["first"], arabic["last"]))
        at = 4 * (0x0628 - arabic["first"])
        self.assertEqual([0xFE91, 0xFE92, 0xFE90, 0xFE8F], arabic["forms"][at:at + 4])
        ligatures, at = arabic["ligatures"], 0
        while ligatures[at] != 0xFEDF:
            at += 2 + 2 * ligatures[at + 1]
        self.assertEqual(14, ligatures[at + 1])
        self.assertEqual([0xFE8E, 0xFEFB], ligatures[at + 2 + 2 * 13:at + 2 + 2 * 14])

    def test_the_ported_tables_carry_harfbuzz_s_origin(self):
        for name, source in generate.PORTED.items():
            lines = self.files[f"{generate.DATA_DIR}/{name}.g.cs"].split("\n")
            self.assertEqual(f"// Origin: {generate.HARFBUZZ_SOURCE}{source}", lines[0])
            self.assertEqual("// Version: HarfBuzz 11.4.5, ported to C#.", lines[1])
        self.assertTrue(self.files[f"{generate.DATA_DIR}/BidiTable.g.cs"].startswith("// <auto-generated>"))

    def test_derived_values(self):
        use = self.model["tries"]["UseCategoryTable"][0].values
        self.assertEqual(generate.USE_NUMBERS["B"], use[0x0915])
        self.assertEqual(generate.USE_NUMBERS["VPre"], use[0x093F])
        self.assertEqual(generate.USE_NUMBERS["O"], use[0x0627])  # Arabic is a disabled USE script
        indic = self.model["tries"]["IndicCategoryTable"][0].values
        palette = self.model["indic_palette"]
        self.assertEqual(generate.INDIC_CATEGORY_NUMBERS["Ra"] | generate.INDIC_POSITION_NUMBERS["BASE_C"] << 8,
                         palette[indic[0x0930]])
        self.assertEqual(generate.INDIC_POSITION_NUMBERS["END"] << 8, palette[indic[0x0041]])
        self.assertEqual(961, len(self.model["composable"]))


class ConstraintSetTests(unittest.TestCase):
    def test_a_sequence_another_one_starts_stands_for_both(self):
        constraints = generate.ConstraintSet([1, 2, 3])
        constraints.add([1, 2])
        constraints.add([1, 4, 5])
        constraints.add([1, 2, 6])
        self.assertEqual([(1, 2), (1, 4, 5)], list(constraints.sequences()))

    def test_script_tags_are_big_endian(self):
        self.assertEqual(0x4C61746E, generate.script_tag("Latn"))


if __name__ == "__main__":
    unittest.main()
