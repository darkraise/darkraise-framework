"""The list of BMP test files whose outcome the simple-formats epic changes (spec Decision 3)."""
import json
import os
import re
import sys
import unittest

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ROOT = os.path.dirname(TOOLS)
sys.path.insert(0, os.path.join(TOOLS, "conformance"))

CODEC_TESTS = os.path.join(ROOT, "tests", "Darkraise.Tests", "Imaging", "Codecs", "Bmp", "BmpCodecTests.cs")
WIC_TESTS = os.path.join(ROOT, "tests", "Darkraise.Win32UI.Tests", "Imaging", "Formats", "Bmp", "BmpWicParityTests.cs")
CHANGES = os.path.join(TOOLS, "conformance", "bmp_outcome_changes.json")
MALFORMED = "Decode_ABitCountTheCompressionCannotHave_IsMalformed"


def read(path):
    with open(path, encoding="utf-8") as f:
        return f.read()


def test_methods(source):
    """{name: body} of the [Fact] and [Theory] methods of a C# test file."""
    found = list(re.finditer(r"\[(?:Fact|Theory)\](?:\s*\[[^\n]*\])*\s*public \w+ (\w+)\(", source))
    return {match.group(1): source[match.end():(found[i + 1].start() if i + 1 < len(found) else len(source))]
            for i, match in enumerate(found)}


class BmpOutcomeChangesTests(unittest.TestCase):
    def table(self):
        import bmp_outcome_probe
        return bmp_outcome_probe.TABLE

    def test_probe_covers_every_test_and_variant(self):
        table = self.table()
        tests = {row["test"] for row in table}
        decoding = [name for name, body in test_methods(read(CODEC_TESTS)).items()
                    if re.search(r"\bDecode\(|\.Decode\(|\.DecodeRegion\(|AssertMalformed\(", body)]
        self.assertGreater(len(decoding), 25)
        self.assertEqual([name for name in decoding if name not in tests], [])
        variants = re.findall(r'\["([^"]+)"\] = \(\) =>', read(WIC_TESTS))
        self.assertGreater(len(variants), 25)
        wic = {row["variant"] for row in table if row["test"] == "EveryVariantWicAccepts_DecodesAsWicDecodesIt"}
        self.assertEqual([name for name in variants if name not in wic], [])
        self.assertEqual(len({row["name"] for row in table}), len(table))

    def test_entries_are_well_formed(self):
        # The variant is checked against the probe's table, which keeps the rows as they were before the epic: the
        # decoder tasks remove the ruled rows from the C# file, and this record must stay valid after they do.
        variants = {}
        for row in self.table():
            variants.setdefault(row["test"], set()).add(row["variant"])
        methods = set(test_methods(read(CODEC_TESTS))) | set(test_methods(read(WIC_TESTS)))
        entries = json.loads(read(CHANGES))
        self.assertTrue(entries)
        for entry in entries:
            label = (entry.get("test"), entry.get("variant"))
            self.assertEqual(sorted(entry), ["libnsbmp", "listRow", "new", "ruling", "test", "today", "variant"], label)
            self.assertIn(entry["test"], methods, label)
            self.assertIn(entry["variant"], variants[entry["test"]], label)
            for field in ("today", "new"):
                self.assertTrue(isinstance(entry[field], str) and entry[field].strip(), label)
            self.assertNotEqual(entry["today"], entry["new"], label)
            self.assertRegex(entry["listRow"], r"^(B \([a-k]\)|Decision 4)$", label)
            self.assertIn(entry["libnsbmp"], ("agrees", "differs", "refuses"), label)
            self.assertIn(entry["ruling"], (None, "new", "keep"), label)
        self.assertEqual(len({(entry["test"], entry["variant"]) for entry in entries}), len(entries))

    def test_known_changes_are_listed(self):
        listed = {(entry["test"], entry["variant"]) for entry in json.loads(read(CHANGES))}
        for variant in ("(40, 24, 4)", "(40, 32, 6)", "(40, 2, BiRgb)"):
            self.assertIn((MALFORMED, variant), listed)
        self.assertIn(("Decode_TruncatedPixelsOrMasks_IsMalformed", "valid[..^2]"), listed)
        self.assertIn(("Decode_Rle8_PaintsRunsAbsoluteRunsAndJumps_AndLeavesTheRestTransparent", None), listed)

    def test_parity_list_matches_the_ruling(self):
        block = re.search(r"\bDiffersFromWic =[^{;]*\{(.*?)\n    \};", read(WIC_TESTS), re.S)
        self.assertIsNotNone(block, "BmpWicParityTests has no DiffersFromWic list")
        listed = re.findall(r'^\s*\["([^"]+)"\] =', block.group(1), re.M)
        ruled = [entry["variant"] for entry in json.loads(read(CHANGES))
                 if entry["test"] == "EveryVariantWicAccepts_DecodesAsWicDecodesIt" and entry["ruling"] == "new"]
        self.assertGreater(len(ruled), 0)
        self.assertEqual(len(set(listed)), len(listed))
        self.assertEqual(sorted(listed), sorted(ruled))


if __name__ == "__main__":
    unittest.main()
