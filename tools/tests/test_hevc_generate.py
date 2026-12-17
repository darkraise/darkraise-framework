"""tools/conformance/hevc_generate.py: bit and NAL unit handling, header rewrites located from a trace, the PNG and
YUV sources, the trace cut, the committed conformance/hevc corpus, and (where hevc_build.py's references are built)
one case encoded, decoded and rewritten here."""

import hashlib
import json
import os
import struct
import sys
import tempfile
import unittest
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
CONFORMANCE = os.path.join(os.path.dirname(HERE), "conformance")
sys.path.insert(0, CONFORMANCE)

import hevc_build  # noqa: E402
import hevc_generate as g  # noqa: E402

CORPUS = os.path.join(g.DEFAULT_ROOT, "hevc")
LFS_POINTER = b"version https://git-lfs.github.com/spec/v1"


def references_built():
    return not hevc_build.check(hevc_build.load_pins())


def nal(nal_type, rbsp):
    return bytes([nal_type << 1, 1]) + g.escape(rbsp)


def trailing(bits):
    bits += "1"
    return bits + "0" * (-len(bits) % 8)


def trace_line(name, descriptor, value):
    return f"       0  {name:<50} {descriptor:<5} : {value}"


# A PPS-like unit and a slice segment whose elements the trace below lists.
PPS_ELEMENTS = [("pps_pic_parameter_set_id", "ue(v)", 0), ("init_qp_minus26", "se(v)", -3), ("flag", "u(1)", 1),
                ("three", "u(3)", 5)]
SLICE_ELEMENTS = [("first_slice_segment_in_pic_flag", "u(1)", 1), ("slice_type", "ue(v)", 2),
                  ("slice_qp_delta", "se(v)", 4)]
SLICE_DATA = b"\x00\x00\x01\x00\x00\x02\xab"


def element_bits(elements):
    return "".join(g.code_bits(d, v) for _, d, v in elements)


def synthetic():
    pps_bits = trailing(element_bits(PPS_ELEMENTS))
    slice_bits = trailing(element_bits(SLICE_ELEMENTS))
    data = (b"\x00\x00\x00\x01" + nal(34, g.from_bits(pps_bits)) + b"\x00\x00\x01"
            + nal(1, g.from_bits(slice_bits) + SLICE_DATA))
    lines = ["=========== Picture Parameter Set  ==========="]
    lines += [trace_line(*e) for e in PPS_ELEMENTS]
    stop = len(element_bits(PPS_ELEMENTS))
    lines += [trace_line("rbsp_stop_one_bit", "u(1)", 1)]
    lines += [trace_line("rbsp_alignment_zero_bit", "u(1)", 0)] * (-(stop + 1) % 8)
    lines += ["=========== Slice ===========", "@ slice_segment 0 0 0 0 0"]
    lines += [trace_line(*e) for e in SLICE_ELEMENTS]
    return data, "\n".join(lines) + "\n"


def png(width, height, rows, filters):
    """An 8-bit RGB PNG with each row written under the given filter type."""
    raw = bytearray()
    previous = bytes(width * 3)
    for row, kind in zip(rows, filters):
        out = bytearray()
        for i in range(len(row)):
            a = row[i - 3] if i >= 3 else 0
            b = previous[i]
            c = previous[i - 3] if i >= 3 else 0
            predictor = {0: 0, 1: a, 2: b, 3: (a + b) >> 1}.get(kind)
            if kind == 4:
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                predictor = a if pa <= pb and pa <= pc else b if pb <= pc else c
            out.append((row[i] - predictor) & 255)
        raw += bytes([kind]) + out
        previous = row

    def chunk(kind, body):
        return struct.pack(">I", len(body)) + kind + body + struct.pack(">I", zlib.crc32(kind + body))

    header = struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(bytes(raw))) + chunk(
        b"IEND", b"")


class BitTests(unittest.TestCase):
    def test_exp_golomb_codes(self):
        self.assertEqual(g.code_bits("ue(v)", 0), "1")
        self.assertEqual(g.code_bits("ue(v)", 4), "00101")
        self.assertEqual(g.code_bits("se(v)", 1), "010")
        self.assertEqual(g.code_bits("se(v)", -1), "011")
        self.assertEqual(g.code_bits("u(3)", 5), "101")

    def test_refuses_a_value_its_descriptor_cannot_hold(self):
        with self.assertRaisesRegex(g.CorpusError, "u\\(3\\) cannot hold 8"):
            g.code_bits("u(3)", 8)
        with self.assertRaisesRegex(g.CorpusError, "ue\\(v\\) cannot hold -1"):
            g.code_bits("ue(v)", -1)

    def test_escape_inserts_emulation_prevention(self):
        self.assertEqual(g.escape(b"\x00\x00\x01\x00\x00\x04\x00\x00"), b"\x00\x00\x03\x01\x00\x00\x04\x00\x00\x03")
        self.assertEqual(g.unescape(b"\x00\x00\x03\x01\x00\x00\x04"), b"\x00\x00\x01\x00\x00\x04")

    def test_split_annexb_reads_both_start_codes(self):
        units = g.split_annexb(b"\x00\x00\x00\x01\x40\x01\xaa\x00\x00\x01\x42\x01\xbb\xcc")
        self.assertEqual(units, [(4, b"\x40\x01\xaa"), (3, b"\x42\x01\xbb\xcc")])

    def test_split_annexb_refuses_leading_bytes(self):
        with self.assertRaisesRegex(g.CorpusError, "does not start with a start code"):
            g.split_annexb(b"\xff\x00\x00\x01\x40\x01")


class TraceSectionTests(unittest.TestCase):
    def test_joins_a_sub_section_and_ignores_syntax_lines(self):
        text = "\n".join(["=========== SEI message ===========", trace_line("payload_type", "u(8)", 132),
                          "=========== Decoded picture hash SEI message ===========",
                          trace_line("hash_type", "u(8)", 0), "@ ctu 0 0 0"])
        self.assertEqual(g.parse_trace_sections(text),
                         [("sei", [("payload_type", "u(8)", 132), ("hash_type", "u(8)", 0)])])


class StreamTests(unittest.TestCase):
    def setUp(self):
        self.data, self.trace = synthetic()
        self.stream = g.Stream(self.data, self.trace)

    def test_locates_the_elements(self):
        self.assertEqual(self.stream.value("pps", "init_qp_minus26"), -3)
        self.assertEqual(self.stream.value("slice", "slice_qp_delta"), 4)
        self.assertEqual(self.stream.nals[1].header_bits, len(element_bits(SLICE_ELEMENTS)))

    def test_rewriting_old_values_gives_the_stream_back(self):
        edits = [g.e(kind, name, value) for kind, elements in (("pps", PPS_ELEMENTS), ("slice", SLICE_ELEMENTS))
                 for name, _, value in elements]
        self.assertEqual(self.stream.edit(edits), self.data)

    def test_a_longer_code_moves_the_trailing_bits(self):
        edited = self.stream.edit([g.e("pps", "init_qp_minus26", 26)])
        units = g.split_annexb(edited)
        rbsp = g.unescape(units[0][1][2:])
        elements = [(n, d, 26 if n == "init_qp_minus26" else v) for n, d, v in PPS_ELEMENTS]
        self.assertEqual(g.to_bits(rbsp), trailing(element_bits(elements)))
        self.assertEqual(units[1], (3, nal(1, g.from_bits(trailing(element_bits(SLICE_ELEMENTS))) + SLICE_DATA)))

    def test_a_slice_header_edit_keeps_the_slice_data(self):
        edited = self.stream.edit([g.e("slice", "slice_type", bits="01" + g.ue_bits(2))])
        rbsp = g.unescape(g.split_annexb(edited)[1][1][2:])
        header = "1" + "01" + g.ue_bits(2) + g.code_bits("se(v)", 4)
        self.assertEqual(rbsp, g.from_bits(trailing(header)) + SLICE_DATA)

    def test_refuses_a_trace_that_does_not_match_the_bits(self):
        with self.assertRaisesRegex(g.CorpusError, "differ from the values its trace gives"):
            g.Stream(self.data, self.trace.replace(": -3", ": 3"))

    def test_refuses_a_trace_section_of_another_kind(self):
        with self.assertRaisesRegex(g.CorpusError, "meets trace section"):
            g.Stream(self.data, self.trace.replace("Picture Parameter Set", "Sequence Parameter Set"))

    def test_headers_record_the_values(self):
        headers = self.stream.headers()
        self.assertEqual(headers["pps"], [{name: value for name, _, value in PPS_ELEMENTS}])
        self.assertEqual(headers["slices"][0]["slice_qp_delta"], 4)


class TraceCtuTests(unittest.TestCase):
    TRACE = "\n".join(["@ slice_segment 0 0 0 0 0", "@ ctu 0 0 0", "@ pcm_flag 0 0 0", "@ ctu 64 0 1",
                       "@ pcm_flag 64 0 1", "@ cu_qp_delta 64 0 2 30", "@ ctu 0 64 2", "@ slice_segment 0 0 0 2 0",
                       "@ ctu 64 64 3"])

    def test_the_fewest_ctus_holding_each_tool(self):
        self.assertEqual(g.trace_ctus(self.TRACE, ["pcm"]), 2)
        self.assertEqual(g.trace_ctus(self.TRACE, ["pcm", "second-slice"]), 3)

    def test_refuses_a_tool_the_trace_lacks(self):
        with self.assertRaisesRegex(g.CorpusError, "no bypass"):
            g.trace_ctus(self.TRACE, ["bypass"])


class SourceTests(unittest.TestCase):
    def test_reads_every_png_filter(self):
        rows = [bytes((x * 37 + y * 11 + c * 5) & 255 for x in range(4) for c in range(3)) for y in range(5)]
        with tempfile.TemporaryDirectory() as work:
            path = os.path.join(work, "t.png")
            with open(path, "wb") as f:
                f.write(png(4, 5, rows, [0, 1, 2, 3, 4]))
            self.assertEqual(g.read_png(path), (4, 5, rows))

    def test_yuv_of_white_and_black(self):
        rgb = [b"\xff" * 6, b"\x00" * 6]
        self.assertEqual(g.yuv_file(rgb, 2, 2, "420", 8, 8), bytes([235, 235, 16, 16, 128, 128]))
        ten = g.yuv_file([b"\xff" * 6] * 2, 2, 2, "420", 10, 10)
        self.assertEqual(ten, b"".join(v.to_bytes(2, "little") for v in (940, 940, 940, 940, 512, 512)))
        self.assertEqual(g.yuv_file(rgb, 2, 2, "400", 8, 8), bytes([235, 235, 16, 16]))

    def test_each_layout_writes_its_chroma_planes(self):
        rgb = [bytes(range(i, i + 12)) for i in range(2)]
        for layout, chroma in (("400", 0), ("420", 2), ("422", 4), ("444", 8)):
            self.assertEqual(len(g.yuv_file(rgb, 4, 2, layout, 8, 8)), 8 + 2 * chroma, layout)
        self.assertEqual(g.yuv_file([b"\xff" * 6], 2, 1, "444", 8, 8), bytes([235, 235, 128, 128, 128, 128]))

    def test_mixed_depths_write_every_sample_in_two_bytes(self):
        out = g.yuv_file([b"\xff" * 6] * 2, 2, 2, "420", 8, 10)
        self.assertEqual(out, b"".join(v.to_bytes(2, "little") for v in (235, 235, 235, 235, 512, 512)))

    def test_inputs_are_the_kodak_files_the_cases_crop(self):
        for path in g.inputs():
            self.assertTrue(path.startswith("tests/assets/verification/benchmark/png/images/kodim"), path)
            self.assertTrue(os.path.isfile(os.path.join(g.REPO, path)), path)


class RenderTests(unittest.TestCase):
    def test_scalar_lists_and_leaf_objects_stay_on_one_line(self):
        value = {"a": [1, 2], "b": [{"c": 1, "d": [3]}], "e": {"f": {"g": 1}}}
        self.assertEqual(g.render_json(value),
                         '{\n "a": [1, 2],\n "b": [\n  {"c": 1, "d": [3]}\n ],\n "e": {\n  "f": {"g": 1}\n }\n}')
        self.assertEqual(json.loads(g.render_json(value)), value)


class CommittedCorpusTests(unittest.TestCase):
    def setUp(self):
        with open(os.path.join(CORPUS, "cases.json"), encoding="utf-8") as f:
            self.cases = json.load(f)["cases"]
        with open(os.path.join(CORPUS, "source.json"), encoding="utf-8") as f:
            self.source = json.load(f)

    def test_source_keeps_the_pins_hevc_build_reads(self):
        pins = hevc_build.load_pins()
        self.assertEqual(self.source["hm"], pins["hm"])
        self.assertEqual(self.source["patches"], pins["patches"])
        self.assertEqual(self.source["generator"], "tools/conformance/hevc_generate.py")

    def test_every_case_file_is_listed_and_matches(self):
        listed = {row["file"] for row in self.cases}
        on_disk = {f"cases/{name}" for name in os.listdir(os.path.join(CORPUS, "cases"))}
        self.assertEqual(listed, on_disk)
        for row in self.cases:
            with open(os.path.join(CORPUS, row["file"]), "rb") as f:
                data = f.read()
            if data.startswith(LFS_POINTER):
                continue
            self.assertEqual(hashlib.sha256(data).hexdigest(), row["sha256"], row["id"])
            self.assertEqual(len(data), row["bytes"], row["id"])

    def test_case_ids_and_recipes_match_the_generator(self):
        decode = {row["id"] for row in self.cases if row["expected"]["outcome"] == "decode"}
        self.assertTrue({c["id"] for c in g.CASES} <= decode)
        recipes = {row["id"]: row.get("recipe") for row in self.cases}
        for c in g.CASES + g.UNSUPPORTED_CASES:
            self.assertEqual(recipes[c["id"]], g.recipe_of(c), c["id"])


@unittest.skipUnless(references_built(), "hevc_build.py's references are not built")
class ReferenceTests(unittest.TestCase):
    def test_a_case_encodes_decodes_and_rewrites(self):
        tools = g.Tools(hevc_build.load_pins())
        c = g.case("t", "unfiltered", g.kodak("kodim05", 256, 128), (64, 32), g.UNFILTERED)
        with tempfile.TemporaryDirectory() as work:
            data = tools.encode(c, work)
            analysis = tools.decode(data, work)
            picture = analysis["pictures"][0]
            self.assertEqual((picture["width"], picture["height"], picture["layout"]), (64, 32, "420"))
            self.assertEqual(set(picture["hash"]), {"type", "y", "u", "v"})
            self.assertEqual(g.uses_of(analysis)["deblocking-disabled-pps"], 1)
            stream = analysis["stream"]
            qp = stream.value("pps", "init_qp_minus26")
            self.assertEqual(stream.edit([g.e("pps", "init_qp_minus26", qp)]), data)
            edited = stream.edit([g.e("pps", "init_qp_minus26", 26)])
            pps = g.unescape(g.split_annexb(edited)[stream.of_kind("pps")[0]][1][2:])
            _, _, _, offset, _ = next(x for x in stream.nals[stream.of_kind("pps")[0]].elements
                                      if x[0] == "init_qp_minus26")
            self.assertTrue(g.to_bits(pps)[offset:].startswith(g.code_bits("se(v)", 26)))


if __name__ == "__main__":
    unittest.main()
