"""tools/conformance/jpeg2000_generate.py without the reference tools: the packet header bits, the refinement passes it
adds to a high throughput codestream, the window cut from a whole decode, the case list and the pins. The cases
themselves are checked against OpenJPEG when the corpus is generated."""

import json
import os
import struct
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "conformance"))

import generate  # noqa: E402
import jpeg2000_build  # noqa: E402
import jpeg2000_generate as g  # noqa: E402

CORPUS = os.path.dirname(g.COMMITTED)


def load(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


class PacketBitsTests(unittest.TestCase):
    def test_a_zero_bit_follows_every_ff_byte(self):
        bits = g.PacketBits()
        bits.write(0xFFF, 12)
        # 0xFF, then a stuffed zero and the last four ones, then padding.
        self.assertEqual(bytes([0xFF, 0b01111000]), bits.aligned())
        ends = g.PacketBits()
        ends.write(0xFF, 8)
        self.assertEqual(bytes([0xFF, 0x00]), ends.aligned())

    def test_what_is_written_is_read_back(self):
        values = [(1, 1), (0xFF, 8), (0x7FFF, 15), (0, 3), (0b1011, 4), (0xFFFF, 16), (5, 7)]
        written = g.PacketBits()
        for value, count in values:
            written.write(value, count)
        data = written.aligned()
        reader = g.PacketBits(data + b"\x55")
        self.assertEqual([value for value, _ in values], [reader.read(count) for _, count in values])
        self.assertEqual(len(data), reader.end())


def codestream(blocks):
    """A one-tile codestream of one packet a block, each holding one cleanup pass of the bytes given, with only the
    marker fields refined() edits filled in."""
    siz = b"\xff\x51" + struct.pack(">H", 41) + bytes(36) + b"\x07\x01\x01"
    cod = b"\xff\x52" + struct.pack(">H", 12) + bytes(8) + b"\x40\x01"
    qcd = b"\xff\x5c" + struct.pack(">H", 4) + b"\x40\x40"
    packets = b""
    for zeros, cleanup in blocks:
        header = g.PacketBits()
        header.write(0b11, 2)
        header.write(1, zeros + 1)
        header.write(0)
        bits = max(3, len(cleanup).bit_length())
        header.write((1 << bits - 3) - 1 << 1, bits - 2)
        header.write(len(cleanup), bits)
        packets += header.aligned() + cleanup
    sot = b"\xff\x90" + struct.pack(">HHIBB", 10, 0, 14 + len(packets), 0, 1)
    return b"\xff\x4f" + siz + cod + qcd + sot + b"\xff\x93" + packets + b"\xff\xd9"


class RefinedTests(unittest.TestCase):
    BLOCKS = ((3, b"\x11" * 90), (0, b"\x22" * 5))

    def packets(self, stream, two):
        """(zero bit-planes, cleanup bytes, refinement bytes) of each packet of a refined stream."""
        at, found = stream.index(b"\xff\x93") + 2, []
        while stream[at:] != b"\xff\xd9":
            header = g.PacketBits(stream[at:])
            self.assertEqual(3, header.read(2))
            zeros = 0
            while not header.read():
                zeros += 1
            if two:
                self.assertEqual(0b1100, header.read(4))
            else:
                self.assertEqual(0b10, header.read(2))
            width = 3
            while header.read():
                width += 1
            cleanup, extra = header.read(width), header.read(width + two)
            at += header.end()
            found.append((zeros, stream[at:at + cleanup], stream[at + cleanup:at + cleanup + extra]))
            at += cleanup + extra
        return found

    def test_every_block_gains_its_passes_and_the_tile_part_its_length(self):
        plain = codestream(self.BLOCKS)
        for passes, length in ((1, None), (2, None), (2, 40)):
            with self.subTest(passes=passes, length=length):
                stream = g.refined(plain, passes, 2, 7, 8, length)
                found = self.packets(stream, passes == 2)
                self.assertEqual(list(self.BLOCKS), [(zeros, cleanup) for zeros, cleanup, _ in found])
                self.assertEqual([length or 15, length or 8], [len(extra) for _, _, extra in found])
                part = stream.index(b"\xff\x90")
                self.assertEqual(len(stream) - 2 - part, struct.unpack_from(">I", stream, part + 6)[0])
                # Two more bit-planes in the sample depth and in the exponent, and the block style bit.
                self.assertEqual(9, stream[stream.index(b"\xff\x51") + 40])
                self.assertEqual(0x48, stream[stream.index(b"\xff\x52") + 12])
                self.assertEqual(0x50, stream[stream.index(b"\xff\x5c") + 5])

    def test_the_bytes_are_seeded_and_hold_no_marker(self):
        first, again = (g.refinement(500, g.noise(3)) for _ in range(2))
        self.assertEqual(first, again)
        self.assertNotEqual(first, g.refinement(500, g.noise(4)))
        self.assertIn(b"\xff\x7f", first)
        self.assertNotEqual(0xFF, first[-1])
        self.assertTrue(all(b < 0x80 for a, b in zip(first, first[1:]) if a == 0xFF))

    def test_an_empty_or_refined_block_is_refused(self):
        with self.assertRaises(g.GenerateError):
            g.refined(g.refined(codestream(self.BLOCKS), 1, 1, 1), 1, 1, 1)


class WindowTests(unittest.TestCase):
    """A 6x4 component at (2, 1) whose samples are 10 y + x, and a window of it."""

    HEADER = {"components": [{"x0": 4, "y0": 2, "w": 3, "h": 2}]}
    CUT = struct.pack("<6i", 12, 13, 14, 22, 23, 24)

    def cut(self, path, data):
        def run(command, **_):
            with open(command[3], "wb") as f:
                f.write(struct.pack("<24i", *(10 * y + x for y in range(4) for x in range(6))))
            self.commands.append(command[4:])
            return type("Done", (), {"stdout": json.dumps({"components": [{"x0": 2, "y0": 1, "w": 6, "h": 4}]})})

        self.commands = []
        original, g.run = g.run, run
        try:
            with tempfile.TemporaryDirectory() as work:
                bench = g.Bench("bin", work, work)
                return bench.window("name", path, ["--stored", "--area", "4,2,7,4"], self.HEADER, data)
        finally:
            g.run = original

    def test_the_window_is_the_whole_decode_cropped(self):
        self.assertEqual(self.CUT, self.cut("a.j2k", self.CUT))
        self.assertEqual([["--stored"]], self.commands)

    def test_openjpegs_own_window_must_agree_except_for_high_throughput(self):
        with self.assertRaises(g.GenerateError):
            self.cut("a.j2k", bytes(24))
        self.assertEqual(self.CUT, self.cut("a.j2c", bytes(24)))


class Names:
    """Stands in for Bench: the names and refusals of the cases, no file. A case's file is made by a call back into the
    bench, which this one never lets happen."""

    compress = ht = None

    def __init__(self):
        self.cases, self.decodes = {}, []

    def case(self, name, groups, make, decodes=(), warnings=None, refuse=None, twice=False, suffix="j2k", channels=None):
        if name in self.cases:
            raise AssertionError(f"two cases are named {name}")
        self.cases[name] = (suffix, refuse is not None)


class CorpusTests(unittest.TestCase):
    def test_the_committed_corpus_is_the_case_list(self):
        names = Names()
        g.commit_cases(names)
        committed = {case["id"]: (case["input"].rsplit(".", 1)[1], case["outcome"] != "decode")
                     for case in load(g.COMMITTED)["cases"]}
        self.assertEqual(committed, names.cases)
        self.assertEqual(sorted(committed), [case["id"] for case in load(g.COMMITTED)["cases"]])

    def test_every_vector_and_decode_names_a_case(self):
        cases = {case["id"] for case in load(g.COMMITTED)["cases"]}
        self.assertLessEqual(set(g.VECTOR_CASES), cases)
        self.assertLessEqual({entry["input"] for entry in load(os.path.join(CORPUS, "components.json"))["decodes"]}, cases)

    def test_no_case_waits_for_the_decoder(self):
        for corpus in ("jpeg2000", "jpeg2000-t803"):
            manifest = load(os.path.join(os.path.dirname(CORPUS), corpus, "manifest.json"))
            self.assertEqual([], [case["id"] for case in manifest["cases"] if case.get("pending")])

    def test_the_t803_files_are_described_and_not_committed(self):
        folder = os.path.join(os.path.dirname(CORPUS), "jpeg2000-t803")
        self.assertEqual("generated", next(
            asset["storage"] for asset in load(os.path.join(os.path.dirname(os.path.dirname(CORPUS)), "register.json"))["assets"]
            if asset["id"] == "conformance.jpeg2000-t803"))
        with open(os.path.join(os.path.dirname(HERE), os.pardir, ".gitignore"), encoding="utf-8") as f:
            ignored = f.read().splitlines()
        relative = "tests/assets/verification/conformance/jpeg2000-t803"
        for part in ("cases", "references"):
            self.assertTrue(any(line.strip("/") == f"{relative}/{part}" for line in ignored), part)
        self.assertTrue(os.path.isfile(os.path.join(folder, "manifest.json")))


class PinTests(unittest.TestCase):
    def test_the_libraries_are_release_archives_with_their_hashes(self):
        pins = jpeg2000_build.load_pins()
        self.assertEqual({"openjpeg": "2.5.4", "openjph": "0.33.0"}, {name: pin["version"] for name, pin in pins.items()})
        for pin in pins.values():
            self.assertRegex(pin["url"], r"^https://github\.com/.*\.tar\.gz$")
            self.assertRegex(pin["sha256"], r"^[0-9a-f]{64}$")

    def test_generate_lists_the_three_corpora(self):
        for name in ("jpeg2000", "jpeg2000-t803", "jpeg2000-encode"):
            self.assertIn(name, generate.FORMATS)
        self.assertEqual("openjpeg", generate.FORMATS["jpeg2000"]["build"])


if __name__ == "__main__":
    unittest.main()
