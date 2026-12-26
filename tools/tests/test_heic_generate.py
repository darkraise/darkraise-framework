"""tools/conformance/heic_generate.py: the hvcC record, items and their round trip through the box writer, the depth
SEI libheif reads, the colour rule, the case list, and (where hevc_build.py's references are built) one file
encoded, written and referenced here."""

import os
import struct
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "conformance"))

import hevc_build  # noqa: E402
import hevc_generate as hg  # noqa: E402
import heic_generate as g  # noqa: E402
from avif_decode_generate import Heif  # noqa: E402


def references_built():
    return not hevc_build.check(hevc_build.load_pins())


def trailing(bits):
    bits += "1"
    return bits + "0" * (-len(bits) % 8)


PTL = bytes([0x01, 0x60, 0, 0, 0, 0x90, 0, 0, 0, 0, 0, 0x5D])


def sps_nal(width, height, chroma=1, depth=(8, 8), window=None):
    """An SPS NAL unit whose fields up to the coding block sizes are those given (CTB 64)."""
    bits = format(0x01, "08b") + "".join(format(b, "08b") for b in PTL) + hg.ue_bits(0) + hg.ue_bits(chroma)
    bits += hg.ue_bits(width) + hg.ue_bits(height)
    if window:
        bits += "1" + "".join(hg.ue_bits(v) for v in window)
    else:
        bits += "0"
    bits += hg.ue_bits(depth[0] - 8) + hg.ue_bits(depth[1] - 8) + hg.ue_bits(4) + "1" + hg.ue_bits(0) * 3
    bits += hg.ue_bits(0) + hg.ue_bits(3)
    return bytes([33 << 1, 1]) + hg.escape(hg.from_bits(trailing(bits)))


def annexb(width=64, height=48, chroma=1, depth=(8, 8), window=None):
    units = [bytes([32 << 1, 1, 0x0C, 0x01]), sps_nal(width, height, chroma, depth, window),
             bytes([34 << 1, 1, 0xC1]), bytes([35 << 1, 1, 0x50]), bytes([19 << 1, 1, 0xAF, 0x80]),
             bytes([40 << 1, 1, 0x84, 0x80]), bytes([36 << 1, 1])]
    return b"".join(b"\x00\x00\x00\x01" + u for u in units)


def fake_coded():
    coded = {}
    for name, spec in g.STREAMS.items():
        width, height = spec["size"]
        chroma = {"400": 0, "420": 1, "422": 2}[spec["layout"]]
        coded[name] = g.Coded(name, annexb(width, height, chroma, spec["depth"]))
    return coded


class HvccTests(unittest.TestCase):
    def test_record_carries_the_sps_fields_and_arrays(self):
        c = g.Coded("x", annexb(64, 48, chroma=0, depth=(10, 10)))
        record = c.hvcc
        self.assertEqual(record[0], 1)
        self.assertEqual(record[1:13], PTL)
        self.assertEqual(record[13:15], b"\xf0\x00")
        self.assertEqual(record[16] & 3, 0)
        self.assertEqual(record[17] & 7, 2)
        self.assertEqual(record[18] & 7, 2)
        self.assertEqual(record[21] & 3, 3)
        self.assertEqual(record[22], 3)
        at, types = 23, []
        for _ in range(record[22]):
            types.append(record[at] & 63)
            self.assertTrue(record[at] & 0x80)
            count = struct.unpack_from(">H", record, at + 1)[0]
            at += 3
            for _ in range(count):
                at += 2 + struct.unpack_from(">H", record, at)[0]
        self.assertEqual(types, [32, 33, 34])
        self.assertEqual(at, len(record))

    def test_arrays_can_leave_a_type_out(self):
        c = g.Coded("x", annexb())
        record = g.hvcc_payload(c.parameter_sets, arrays=(32, 34))
        self.assertEqual(record[22], 2)

    def test_item_data_is_length_prefixed_without_parameter_sets_or_end_units(self):
        c = g.Coded("x", annexb())
        units, pos = [], 0
        while pos < len(c.payload):
            length = struct.unpack_from(">I", c.payload, pos)[0]
            units.append((c.payload[pos + 4] >> 1) & 63)
            pos += 4 + length
        self.assertEqual(units, [19, 40])

    def test_size_is_the_conformance_window(self):
        c = g.Coded("x", annexb(64, 48, window=(1, 2, 0, 3)))
        self.assertEqual((c.width, c.height), (64 - 2 * 3, 48 - 2 * 3))

    def test_a_written_item_reads_back_as_the_same_stream(self):
        c = g.Coded("x", annexb())
        f = g.File()
        item = f.add_coded(c)
        heif, coded = g.file_coded_items(f.write(item))
        self.assertEqual(heif.major, "heic")
        self.assertEqual(heif.compatible, ["mif1", "heic"])
        self.assertEqual(coded[item].annexb(), c.annexb())

    def test_a_broken_hvcc_reads_as_nothing_to_decode(self):
        c = g.Coded("x", annexb())
        f = g.File()
        item = f.add_coded(c, hvcc=c.hvcc[:10])
        _, coded = g.file_coded_items(f.write(item))
        self.assertEqual(coded, {})


class DepthSeiTests(unittest.TestCase):
    def test_libheif_layout_and_values(self):
        data = g.depth_subtype()
        total, size = struct.unpack_from(">II", data)
        self.assertEqual(total, len(data) - 4)
        self.assertEqual(size, len(data) - 8)
        self.assertEqual((data[8] >> 1) & 63, 39)
        self.assertEqual(data[10], 177)
        self.assertEqual(data[11], len(data) - 12)
        bits = hg.to_bits(data[12:])
        self.assertEqual(bits[:4], "1111")
        at = 4 + 1 + 1  # two ue(v) zeros: the type and the reference view
        values = []
        for _ in range(4):
            sign, exponent, length = int(bits[at]), int(bits[at + 1:at + 8], 2), int(bits[at + 8:at + 13], 2) + 1
            mantissa = int(bits[at + 13:at + 13 + length], 2)
            values.append(g.element_value(sign, exponent, mantissa, length))
            at += 13 + length
        r = g.depth_representation()
        self.assertEqual(values, [r["zNear"], r["zFar"], r["dMin"], r["dMax"]])
        self.assertEqual(values, [0.5, 3.0, 0.25, 12.5])

    def test_element_value_of_a_zero_exponent(self):
        self.assertEqual(g.element_value(1, 0, 3, 2), -(2.0 ** -32) * 3)


class ColourTests(unittest.TestCase):
    def test_colr_wins(self):
        c = g.resolve_colour((1, 13, 1, True), {"colour_description_present_flag": 1, "colour_primaries": 9,
                                                "transfer_characteristics": 16, "matrix_coeffs": 9})
        self.assertEqual(c, {"primaries": 1, "transfer": 13, "matrix": 1, "fullRange": True, "source": "colr"})

    def test_the_vui_description(self):
        c = g.resolve_colour(None, {"video_full_range_flag": 1, "colour_description_present_flag": 1,
                                    "colour_primaries": 9, "transfer_characteristics": 16, "matrix_coeffs": 9})
        self.assertEqual((c["matrix"], c["fullRange"], c["source"]), (9, True, "vui"))

    def test_the_default_is_bt601_with_the_bitstream_range_and_a_warning(self):
        self.assertEqual(g.resolve_colour(None, {}), {"primaries": 2, "transfer": 2, "matrix": 6, "fullRange": False,
                                                      "source": "default", "warning": g.COLOUR_WARNING})
        self.assertTrue(g.resolve_colour(None, {"video_full_range_flag": 1})["fullRange"])


class CaseTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.cases = g.cases(fake_coded(), annexb())

    def test_ids_are_unique(self):
        ids = [c["id"] for c in self.cases]
        self.assertEqual(len(ids), len(set(ids)))

    def test_every_promised_class_has_a_case(self):
        classes = {k for c in self.cases for k in c["classes"]}
        for needed in ("single", "main10", "grid", "grid-partial", "grid-reversed", "iden", "alpha", "alpha-400",
                       "alpha-grid", "alpha-prem", "alpha-limited", "depth", "depth-sei", "aux-other", "clap", "irot",
                       "imir", "transforms", "transform-order", "colour-vui", "colour-nclx", "colour-default", "icc",
                       "exif", "xmp", "aux-transforms", "malformed", "unsupported"):
            self.assertIn(needed, classes)

    def test_refusals_name_a_documented_exception(self):
        for c in self.cases:
            if c["expected"]["outcome"] == "exception":
                self.assertIn(c["expected"]["exception"], (g.MALFORMED, g.UNSUPPORTED), c["id"])
                self.assertTrue({"malformed", "unsupported"} & set(c["classes"]), c["id"])

    def test_every_file_reads_back_with_its_primary(self):
        for c in self.cases:
            heif = Heif.read(c["file"].write(c["primary"]))
            self.assertEqual(heif.primary, c["primary"], c["id"])
            self.assertIn(c["primary"], heif.items, c["id"])

    def test_the_reversed_grid_lists_its_tiles_in_reverse(self):
        case = next(c for c in self.cases if c["id"] == "grid-reversed")
        heif = Heif.read(case["file"].write(case["primary"]))
        tiles = heif.targets("dimg", case["primary"])
        self.assertEqual(tiles, sorted(tiles, reverse=True))

    def test_out_of_order_transforms_put_irot_before_clap(self):
        case = next(c for c in self.cases if c["id"] == "transforms-out-of-order")
        kinds = [p[4:8] for p, _ in case["file"].heif.items[case["primary"]]["props"]]
        self.assertLess(kinds.index(b"irot"), kinds.index(b"clap"))

    def test_auxiliary_transforms_are_reported_raw(self):
        case = next(c for c in self.cases if c["id"] == "depth-transforms")
        heif = case["file"].heif
        depth = case["aux"][0]
        self.assertEqual(g.transforms_of(heif, depth), {"clap": [48, 1, 40, 1, 0, 1, 0, 1], "irot": 1, "imir": None})

    def test_kinds_of_the_urns(self):
        self.assertEqual([g.aux_kind(u) for u in (g.ALPHA_HEVC, g.ALPHA_MPEGB, g.DEPTH_HEVC, g.DEPTH_MPEGB,
                                                  g.GAIN_MAP)], ["Alpha", "Alpha", "Depth", "Depth", "Other"])

    def test_inputs_are_kodak_files_and_the_profile(self):
        paths = g.inputs()
        self.assertTrue(paths[-1].endswith("compact-adobe-compat-v2.icc"))
        self.assertTrue(all(p.startswith("tests/assets/verification/benchmark/png/images/kodim") for p in paths[:-1]))


class ProbeTests(unittest.TestCase):
    def test_the_quarters_of_a_phone_photograph_in_512_tiles(self):
        self.assertEqual([g.probe_layout(q) for q in (1, 2, 3, 4)],
                         [(1008, 756, 2, 2), (2016, 1512, 3, 4), (3024, 2268, 5, 6), (4032, 3024, 6, 8)])

    def test_a_probe_file_is_a_grid_of_the_one_tile(self):
        coded = fake_coded()["colour"]
        heif = Heif.read(g.probe_file(coded, 1))
        grid = heif.items[heif.primary]
        self.assertEqual(grid["type"], "grid")
        tiles = heif.targets("dimg", heif.primary)
        self.assertEqual(len(tiles), 4)
        self.assertTrue(all(heif.items[t]["payload"] == coded.payload for t in tiles))
        self.assertTrue(all(heif.items[t]["hidden"] for t in tiles))


def photographs_fetched():
    """False on a checkout that holds the benchmark photographs as Git LFS pointers."""
    try:
        hg.read_png(os.path.join(hg.KODAK, "kodim23.png"))
        return True
    except hg.CorpusError:
        return False


@unittest.skipUnless(references_built(), "hevc_build.py's references are not built")
@unittest.skipUnless(photographs_fetched(), "the benchmark photographs are Git LFS pointers")
class ReferenceTests(unittest.TestCase):
    def test_a_file_with_depth_is_referenced_by_dec265_and_libheif(self):
        tools = g.Tools()
        with tempfile.TemporaryDirectory() as work:
            coded = {name: g.Coded(name, tools.encode_stream(g.STREAMS[name], work)) for name in ("colour", "depth")}
            f, colour, depth = g.with_aux(coded, "depth", g.DEPTH_HEVC, g.depth_subtype())
            case = g.decode_case("depth-sei", ["depth"], f, colour, "test", aux=[depth])
            files = {}
            row = g.build_row(tools, case, f.write(colour), files, work)
        self.assertEqual([i["item"] for i in row["items"]], [colour, depth])
        self.assertEqual(row["items"][1]["layout"], "400")
        self.assertEqual(row["colour"]["source"], "default")
        self.assertEqual(row["auxiliary"][0]["depthRepresentation"], g.depth_representation())
        self.assertIn(f"references/depth-sei/item-{colour}-y.raw", files)


if __name__ == "__main__":
    unittest.main()
