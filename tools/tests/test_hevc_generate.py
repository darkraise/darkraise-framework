"""tools/conformance/hevc_generate.py: bit and NAL unit handling, header rewrites located from a trace, the PNG and
YUV sources, the trace cut, the committed conformance/hevc corpus, and (where hevc_build.py's references are built)
one case encoded, decoded and rewritten here."""

import contextlib
import hashlib
import io
import json
import os
import struct
import sys
import tempfile
import unittest
import zlib
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
CONFORMANCE = os.path.join(os.path.dirname(HERE), "conformance")
sys.path.insert(0, CONFORMANCE)

import generate  # noqa: E402
import hevc_build  # noqa: E402
import hevc_generate as g  # noqa: E402
import hevc_jctvc_generate as j  # noqa: E402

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


# -- hevc_jctvc_generate.py ------------------------------------------------------------------------------------------

JCTVC = os.path.join(g.DEFAULT_ROOT, "hevc-jctvc")
PTL = bytes([0x01, 0x60, 0, 0, 0, 0x90, 0, 0, 0, 0, 0, 0x5D])


def sps_rbsp(width, height):
    """An SPS whose fields up to the coding block sizes are given: 8-bit 4:2:0, CTB 64."""
    bits = format(0x01, "08b") + "".join(format(b, "08b") for b in PTL) + g.ue_bits(0) + g.ue_bits(1)
    bits += g.ue_bits(width) + g.ue_bits(height) + "0" + g.ue_bits(0) + g.ue_bits(0) + g.ue_bits(4) + "1"
    bits += g.ue_bits(0) * 3 + g.ue_bits(0) + g.ue_bits(3)
    return g.from_bits(trailing(bits))


def pps_rbsp(dependent=0, output_flag=0):
    return g.from_bits(trailing(g.ue_bits(0) + g.ue_bits(0) + str(dependent) + str(output_flag) + "000"))


def slice_rbsp(nal_type, slice_type=2, first=1, dependent=None, address_bits="", output=None):
    bits = str(first) + ("0" if 16 <= nal_type <= 23 else "") + g.ue_bits(0)
    if not first:
        bits += ("" if dependent is None else str(dependent)) + address_bits
    if not dependent:
        bits += g.ue_bits(slice_type) + ("" if output is None else str(output))
    return g.from_bits(trailing(bits + "1010"))


def stream_of(*units):
    return b"".join(b"\x00\x00\x00\x01" + nal(t, rbsp) for t, rbsp in units)


PARAMETERS = [(32, b"\x0c\x01\xff"), (33, sps_rbsp(64, 48)), (34, pps_rbsp())]


class JctvcParseTests(unittest.TestCase):
    def test_sps_fields_and_address_bits(self):
        sps = j.parse_sps(sps_rbsp(200, 100))
        self.assertEqual((sps["pic_width_in_luma_samples"], sps["pic_height_in_luma_samples"]), (200, 100))
        self.assertEqual((sps["chroma_format_idc"], sps["bit_depth_luma_minus8"]), (1, 0))
        self.assertEqual(sps["address_bits"], (4 * 2 - 1).bit_length())

    def test_access_units_and_the_cut(self):
        data = stream_of(*PARAMETERS, (19, slice_rbsp(19)), (1, slice_rbsp(1, slice_type=1)),
                         (39, b"\x05\x01\x00\x80"), (1, slice_rbsp(1)), (22, b"\x12"), (36, b""),
                         (21, slice_rbsp(21)), (8, slice_rbsp(8, slice_type=0)))
        _, aus = j.analyse(data)
        self.assertEqual([[t for _, t in au["nals"]] for au in aus],
                         [[32, 33, 34, 19], [1], [39, 1, 22, 36], [21], [8]])
        self.assertEqual([j.is_intra(au) for au in aus], [True, False, True, True, False])
        cut, kept = j.cut(data)
        self.assertEqual(kept, [0, 2, 3])
        self.assertEqual([(p[0] >> 1) & 63 for _, p in j.nal_units(cut)], [32, 33, 34, 19, 39, 1, 36, 21])

    def test_a_dependent_segment_takes_its_slice_type(self):
        parameters = [(32, b"\x0c\x01\xff"), (33, sps_rbsp(128, 64)), (34, pps_rbsp(dependent=1))]
        data = stream_of(*parameters, (19, slice_rbsp(19)), (19, slice_rbsp(19, first=0, dependent=1,
                                                                             address_bits="1")),
                         (1, slice_rbsp(1)), (1, slice_rbsp(1, slice_type=1, first=0, dependent=0, address_bits="1")))
        _, aus = j.analyse(data)
        self.assertEqual([au["slices"] for au in aus], [[2, 2], [2, 1]])
        self.assertEqual(j.cut(data)[1], [0])

    def test_refuses_a_cut_that_starts_without_an_irap_picture(self):
        with self.assertRaises(g.CorpusError):
            j.cut(stream_of(*PARAMETERS, (1, slice_rbsp(1))))

    def test_hm_lines_that_start_mid_line(self):
        out = ("POC    0 TId: 0 ( I-SLICE, QP 32 ) [DT 0.003] [L0 ] [L1 ] [MD5:a,b,c,(OK)] \n"
               "Short-term reference picture with POC = 16 seems to have been removed.POC   32 TId: 0 ( I-SLICE, "
               "QP 32 ) [DT 0.002] [L0 ] [L1 ] [:,(unk)] \n")
        self.assertEqual(j.poc_lines(out), [(0, "MD5", ["a", "b", "c", "(OK)"]), (32, "", ["", "(unk)"])])

    def test_hash_seis(self):
        md5 = bytes(range(16))
        payload = bytes([0]) + md5 * 3
        crc = bytes([1]) + b"\x12\x34" * 3
        data = stream_of(*PARAMETERS, (19, slice_rbsp(19)), (40, bytes([132, len(payload)]) + payload + b"\x80"),
                         (1, slice_rbsp(1)), (40, bytes([132, len(crc)]) + crc + b"\x80"))
        self.assertEqual(j.hash_seis(data), {0: {"type": "md5", "y": md5.hex(), "u": md5.hex(), "v": md5.hex()},
                                             1: {"type": "crc", "y": 0x1234, "u": 0x1234, "v": 0x1234}})


class JctvcOrderTests(unittest.TestCase):
    def aus(self, *types):
        return [{"nals": [(n, t)] + ([(n, 36)] if eos else []), "slices": [2], "type": t, "output": 1}
                for n, (t, eos) in enumerate(types)]

    def test_rasl_pictures_of_a_starting_cra_are_not_decoded(self):
        aus = self.aus((21, False), (8, False), (1, False), (21, False), (9, False))
        pictures = j.decoded_pictures(aus, [(0, "", []), (4, "", []), (8, "", []), (6, "", [])])
        self.assertEqual([p["au"] for p in pictures], [0, 2, 3, 4])
        self.assertEqual([p["cvsStart"] for p in pictures], [True, False, False, False])

    def test_a_cra_after_an_end_of_sequence_starts_a_sequence(self):
        aus = self.aus((19, False), (1, True), (21, False), (8, False))
        pictures = j.decoded_pictures(aus, [(0, "", []), (1, "", []), (0, "", [])])
        self.assertEqual([p["cvsStart"] for p in pictures], [True, False, True])

    def test_refuses_another_count_than_hm_decoded(self):
        with self.assertRaises(g.CorpusError):
            j.decoded_pictures(self.aus((19, False)), [])

    def test_output_order_is_by_poc_within_each_sequence(self):
        pictures = [{"poc": 0, "output": 1, "cvsStart": True}, {"poc": 4, "output": 1, "cvsStart": False},
                    {"poc": 2, "output": 1, "cvsStart": False}, {"poc": 3, "output": 0, "cvsStart": False},
                    {"poc": 0, "output": 1, "cvsStart": True}]
        self.assertEqual(j.output_order(pictures), [0, 2, 1, 4])


class JctvcZipTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)

    def write_zip(self, members):
        import zipfile

        path = os.path.join(self.tmp.name, "s.zip")
        with zipfile.ZipFile(path, "w") as archive:
            for name, data in members.items():
                archive.writestr(name, data)
        return path

    def test_md5_files_name_the_yuv_or_the_bitstream(self):
        stream = stream_of(*PARAMETERS, (19, slice_rbsp(19)))
        bit_md5 = hashlib.md5(stream).hexdigest()
        path = self.write_zip({"S_1/S_1.bit": stream, "S_1/S_1.md5": "aa" * 16 + "\n",
                               "S_1/S_1.yuv.md5": "# MD5summer\r\n" + "bb" * 16 + " *S_1.yuv\r\n",
                               "S_1/S_1_bit.md5": bit_md5 + " *S_1.bit\n", "S_1/S_1.yuv": b"\x01\x02"})
        member, data, yuv, bit = j.zip_contents(path)
        self.assertEqual((member, data), ("S_1/S_1.bit", stream))
        self.assertEqual(yuv, {"aa" * 16, "bb" * 16, hashlib.md5(b"\x01\x02").hexdigest()})
        self.assertEqual(bit, {bit_md5})

    def test_refuses_a_zip_of_two_bitstreams(self):
        with self.assertRaises(g.CorpusError):
            j.zip_contents(self.write_zip({"a.bit": b"", "b.bit": b""}))

    def test_materialize_fetches_and_cuts_again(self):
        stream = stream_of(*PARAMETERS, (19, slice_rbsp(19)), (1, slice_rbsp(1, slice_type=0)))
        path = self.write_zip({"S_1.bit": stream})
        cut, _ = j.cut(stream)
        with open(path, "rb") as f:
            zip_sha256 = hashlib.sha256(f.read()).hexdigest()
        root = os.path.join(self.tmp.name, "root")
        os.makedirs(os.path.join(root, j.CORPUS))
        row = {"id": "S_1", "file": "cases/S_1.hevc", "sha256": hashlib.sha256(cut).hexdigest(),
               "fetch": {"url": "file://" + path, "sha256": zip_sha256, "member": "S_1.bit"}}
        with open(os.path.join(root, j.CORPUS, "cases.json"), "w", encoding="utf-8") as f:
            json.dump({"schemaVersion": 1, "cases": [row]}, f)
        target = os.path.join(self.tmp.name, "out")
        cache = os.environ.get("DARKRAISE_CONFORMANCE_CACHE")
        os.environ["DARKRAISE_CONFORMANCE_CACHE"] = os.path.join(self.tmp.name, "cache")
        try:
            j.materialize(target, root)
            with open(os.path.join(target, "cases", "S_1.hevc"), "rb") as f:
                self.assertEqual(f.read(), cut)
            row["sha256"] = "0" * 64
            with open(os.path.join(root, j.CORPUS, "cases.json"), "w", encoding="utf-8") as f:
                json.dump({"schemaVersion": 1, "cases": [row]}, f)
            with self.assertRaises(g.CorpusError):
                j.materialize(target, root)
        finally:
            if cache is None:
                del os.environ["DARKRAISE_CONFORMANCE_CACHE"]
            else:
                os.environ["DARKRAISE_CONFORMANCE_CACHE"] = cache


class JctvcGenerateEntryTests(unittest.TestCase):
    """generate.py hevc-jctvc: the lines the references job reads and the nightly job's --materialize."""

    def run_main(self, *argv):
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = generate.main(list(argv))
        return code, out.getvalue(), err.getvalue()

    def test_tools_line_builds_hm(self):
        code, out, err = self.run_main("hevc-jctvc", "--tools")
        self.assertEqual((code, out), (0, "cc=gcc python3 curl git-lfs c++ make patch\n"), err)

    def test_reads_no_committed_input(self):
        code, out, err = self.run_main("hevc-jctvc", "--inputs")
        self.assertEqual((code, out), (0, "\n"), err)

    def test_materialize_runs_the_generator_with_the_target(self):
        with mock.patch.object(generate, "run", return_value=mock.Mock(stdout="")) as run:
            code, out, err = self.run_main("hevc-jctvc", "--materialize", "/x/hevc-jctvc")
        self.assertEqual(code, 0, out + err)
        command = run.call_args.args[0]
        self.assertEqual(command[1:], [os.path.join(CONFORMANCE, "hevc_jctvc_generate.py"), "--materialize",
                                       "/x/hevc-jctvc"])


@unittest.skipUnless(os.path.isfile(os.path.join(JCTVC, "cases.json")), "conformance/hevc-jctvc is not committed")
class JctvcCommittedTests(unittest.TestCase):
    def setUp(self):
        with open(os.path.join(JCTVC, "cases.json"), encoding="utf-8") as f:
            self.cases = json.load(f)["cases"]
        with open(os.path.join(JCTVC, "source.json"), encoding="utf-8") as f:
            self.source = json.load(f)

    def test_nothing_but_the_lists_is_committed(self):
        committed = {name for name in os.listdir(JCTVC) if name != "cases"}
        self.assertEqual(committed, {"source.json", "cases.json"})
        self.assertEqual(self.source["set"], "nightly")

    def test_every_row_is_pinned_by_the_zip_list(self):
        pins = j.load_pins()
        for row in self.cases:
            name = row["fetch"]["url"].rsplit("/", 1)[1]
            self.assertEqual(row["fetch"]["url"], pins["base"] + name, row["id"])
            self.assertEqual(row["fetch"]["sha256"], pins["zips"][name]["sha256"], row["id"])
            self.assertEqual(row["licence"], j.LICENCE, row["id"])
            self.assertEqual(row["expected"]["pictures"], len(row["pictures"]), row["id"])

    def test_every_zip_is_a_case_or_excluded_with_a_reason(self):
        listed = {row["fetch"]["url"].rsplit("/", 1)[1] for row in self.cases}
        excluded = {entry["zip"] for entry in self.source["excluded"]}
        self.assertEqual(listed | excluded, set(j.load_pins()["zips"]))
        self.assertFalse(listed & excluded)

    def test_no_reason_names_a_local_path(self):
        for entry in self.source["excluded"]:
            self.assertEqual(entry["reason"], j.portable_reason(entry["reason"]), entry["zip"])
            self.assertNotIn("/.cache/", entry["reason"], entry["zip"])

    def test_a_reason_loses_the_build_tree(self):
        reason = ("TAppDecoder exited -6: TAppDecoder: /home/runner/.cache/darkraise-tools/hevc/HM-18.0-x/src/HM/source/"
                  "Lib/TLibCommon/TComSlice.cpp:912: Void f(): Assertion `a' failed.")
        self.assertEqual(j.portable_reason(reason), "TAppDecoder exited -6: TAppDecoder: HM/source/Lib/TLibCommon/"
                         "TComSlice.cpp:912: Void f(): Assertion `a' failed.")


def photographs_fetched():
    """False on a checkout that holds the benchmark photographs as Git LFS pointers."""
    try:
        g.read_png(os.path.join(g.KODAK, "kodim23.png"))
        return True
    except g.CorpusError:
        return False


@unittest.skipUnless(references_built(), "hevc_build.py's references are not built")
@unittest.skipUnless(photographs_fetched(), "the benchmark photographs are Git LFS pointers")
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
