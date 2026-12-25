"""tools/conformance/heic_encode_generate.py and heic_encode_build.py: the committed corpus is the one the case list and
the pins give, and the readers of Kvazaar's traces."""

import hashlib
import json
import os
import struct
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "conformance"))

import generate  # noqa: E402
import heic_encode_build as build  # noqa: E402
import heic_encode_generate as g  # noqa: E402

LFS_POINTER = b"version https://git-lfs"


def committed(name):
    with open(os.path.join(g.OUT, name), encoding="utf-8") as f:
        return json.load(f)


def content_sha256(path):
    """The SHA-256 of a committed file's content, which a Git LFS pointer names too; None for the pointer of a .gz file,
    whose recorded hash is that of its unpacked content."""
    data = g.read(path)
    if data.startswith(LFS_POINTER):
        return None if path.endswith(".gz") else data.split(b"oid sha256:")[1][:64].decode()
    return hashlib.sha256(generate.unpacked(path, data)).hexdigest()


def sao_records(trace_content):
    """The SAO records of a CTU trace: whether each is chroma's, and its 16 values."""
    for _, stage, at in g.records(trace_content, "L"):
        if stage == 1:
            _, _, w, h, colour = struct.unpack_from("<5i", trace_content, at)
            start = at + 20 + 2 * (w * h * 3 // 2 if colour else w * h)
            for i in range(2 if colour else 1):
                yield i == 1, struct.unpack_from("<16i", trace_content, start + 64 * i)


class CorpusTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.manifest = committed("encode.json")
        cls.cases = cls.manifest["cases"]

    def test_the_cases_are_the_generators(self):
        fields = ("source", "depth", "chroma", "qp", "speed")
        self.assertEqual({g.case_id(case): case for case in g.CASES},
                         {row["id"]: tuple(row[name] for name in fields) for row in self.cases})
        self.assertEqual(len(g.CASES), len(self.cases))
        self.assertEqual({g.case_id(case) for case in g.CTU_TRACES}, {row["id"] for row in self.cases if "ctus" in row})
        self.assertEqual({f"references/{g.case_id(case)}.kernels.gz" for case in g.KERNEL_TRACES},
                         {row["file"] for row in self.manifest["kernels"]})
        self.assertEqual(list(g.ALPHA_DEPTHS), [row["depth"] for row in self.manifest["alpha"]])

    def test_the_sources_are_the_inputs(self):
        paths = {os.path.normpath(os.path.join(g.OUT, row["file"])): row["sha256"] for row in self.manifest["sources"]}
        self.assertEqual({os.path.normpath(os.path.join(g.REPO, name)) for name in g.inputs()}, set(paths))
        for path, sha256 in paths.items():
            self.assertEqual(sha256, content_sha256(path), path)

    def test_every_reference_is_listed_and_matches(self):
        named = [row[key] for row in self.cases for key in ("planes", "stream", "ctus") if key in row]
        named += [row["file"] for row in self.manifest["kernels"]] + [row["planes"] for row in self.manifest["alpha"]]
        listed = {row["file"]: row["sha256"] for row in self.manifest["files"]}
        self.assertEqual(set(named), set(listed))
        self.assertEqual({f"references/{name}" for name in os.listdir(os.path.join(g.OUT, "references"))}, set(listed))
        for name, sha256 in listed.items():
            self.assertIn(content_sha256(os.path.join(g.OUT, name)), (sha256, None), name)

    def test_an_sao_field_without_a_meaning_is_zero(self):
        """type, edge class, merge left, merge up, two band positions, then per plane an unused offset and four used ones."""
        types = set()
        for row in self.cases:
            data = g.read(os.path.join(g.OUT, row["ctus"])) if "ctus" in row else LFS_POINTER
            if data.startswith(LFS_POINTER):
                continue
            for chroma, sao in sao_records(generate.unpacked(row["ctus"], data)):
                kind = sao[0]
                unused = {6, 11} | (set() if kind == 2 else {1}) | (set() if kind == 1 else {4, 5})
                unused |= set() if chroma else {5, *range(11, 16)}
                unused |= set() if kind else set(range(6, 16))
                self.assertEqual({0}, {sao[i] for i in unused}, (row["id"], sao))
                types.add((chroma, kind))
        if types:
            self.assertEqual({(chroma, kind) for chroma in (False, True) for kind in (0, 1, 2)}, types)

    def test_smooth_is_the_computed_picture(self):
        listed = {row["file"]: row["sha256"] for row in self.manifest["files"]}
        for depth in (8, 10):
            for chroma in (420, 400):
                self.assertEqual(g.sha256(g.smooth_picture(depth, chroma)), listed[f"references/smooth-{depth}-{chroma}.yuv"])

    def test_source_holds_the_options_and_the_pin(self):
        source = committed("source.json")
        pin = build.load_pins()["kvazaar"]
        self.assertEqual("kvazaar " + " ".join(g.FIXED), source["kvazaar"])
        self.assertEqual({name: " ".join(options) for name, options in g.SPEEDS.items()}, source["speeds"])
        self.assertEqual({key: pin[key] for key in ("url", "sha256", "licence")}, source["archive"])
        self.assertEqual(pin["version"], self.manifest["reference"]["kvazaar"])


class BuildTests(unittest.TestCase):
    def test_every_patch_has_its_pinned_hash(self):
        on_disk = {name: generate.file_sha256(os.path.join(build.PATCHES, name))
                   for name in os.listdir(build.PATCHES) if name.endswith(".patch")}
        self.assertEqual(build.load_pins()["patches"], on_disk)


def ctu(stage, size, colour, body):
    return b"L" + bytes([stage]) + struct.pack("<5i", 0, 0, size, size, colour) + body


# An 8x8 CTU has 64 luma samples and, in 4:2:0, 32 of chroma, four 4x4 units of eight bytes whose first is the depth, and
# levels of 4,096 and twice 1,024 coefficients whatever its size.
def searched(depths, colour):
    cells = b"".join(bytes([depth]) + b"\xff" * 7 for depth in depths)
    return ctu(0, 8, colour, bytes(2 * (96 if colour else 64) + 169) + cells + bytes(2 * (6144 if colour else 4096)))


def filtered(types):
    colour = len(types) == 2
    return ctu(1, 8, colour, bytes(2 * (96 if colour else 64)) + b"".join(struct.pack("<16i", t, *[9] * 15) for t in types))


class TraceTests(unittest.TestCase):
    def test_every_kind_of_record_is_stepped_over(self):
        size = 4
        blocks = [
            (b"S", 2 * 16 + 2 * 16 + 4),
            (b"Q", 7 * 4 + 8 + 169 + 5 * 2 * 16),
            (b"R", 5 * 4 + 8 + 169 + 2 * 2 * 16),
            (b"C", 4 * 4 + 169 + 2 * 16 + 8 + 4 + 169),
        ]
        data, expected = b"", []
        for kind, length in blocks:
            expected.append((kind.decode(), size, len(data) + 2))
            data += kind + bytes([size]) + bytes(length)
        expected.append(("M", size, len(data) + 2))
        modes = struct.pack("<i", 3) + bytes(3 * 12)
        data += b"M" + bytes([size]) + bytes(4 * 4 + 8 + 169 + 2 * 16 + 2 * 2 * 9) + modes
        for record, stage in ((searched([1] * 4, 1), 0), (filtered([0]), 1), (ctu(2, 8, 1, bytes(169)), 2)):
            expected.append(("L", stage, len(data) + 2))
            data += record
        self.assertEqual(expected, list(g.records(data, "SQRCML")))
        self.assertEqual([expected[1]], list(g.records(data, "Q")))

    def test_a_cut_or_unknown_record_is_refused(self):
        with self.assertRaisesRegex(g.GenerateError, "inside a record"):
            list(g.records(filtered([0])[:-1], "L"))
        with self.assertRaisesRegex(g.GenerateError, "record 'X'"):
            list(g.records(b"X\x04", "L"))

    def test_largest_cus_counts_the_units_at_depth_zero(self):
        data = searched([0, 1, 0, 3], 1) + filtered([0, 0]) + searched([0, 2, 2, 2], 0)
        self.assertEqual(3, g.largest_cus(data))

    def test_band_offsets_count_luma_and_chroma_apart(self):
        band, edge = 1, 2
        data = filtered([band, edge]) + filtered([band, band]) + filtered([band]) + filtered([0, edge]) + searched([1] * 4, 1)
        self.assertEqual([3, 1], g.band_offsets(data))


if __name__ == "__main__":
    unittest.main()
