"""The pure parts of tools/conformance/avif_decode_generate.py: libavif's clean-aperture rules, the HEIF still reader
and writer, the rulings over a container, and the licence table read from libavif's tests/data/README.md. The
container tests start from fixtures/av1/still-alpha.avif (a still with alpha written by avif_decode_encode); no
reference is run."""

import os
import struct
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
CONFORMANCE = os.path.join(os.path.dirname(HERE), "conformance")
sys.path.insert(0, CONFORMANCE)

import avif_decode_generate as g  # noqa: E402

STILL = os.path.join(HERE, "fixtures", "av1", "still-alpha.avif")
# An AV1 payload the rulings accept: one key frame, operating point 0.
DECODES = {"record": {"sequence": {"operating_point_idc": 0}, "frames": [{"unit": 0}]}, "error": None}


def still():
    with open(STILL, "rb") as f:
        return f.read()


def payloads(heif):
    return {f"item-{item}.obu": DECODES for item, entry in heif.items.items() if entry["type"] == "av01"}


def outcome(heif):
    expected, _ = g.rule(heif.write(), payloads(heif))
    return expected.get("exception", expected["outcome"])


class ClapTests(unittest.TestCase):
    def test_a_half_pixel_offset_that_lands_on_whole_pixels_is_accepted(self):
        self.assertIsNone(g.clap_refusal(g.clap_box([160, 1, 121, 1, 0, 1, -1, 2]), 192, 148))

    def test_libavif_refusals(self):
        cases = {
            "not an integer": ([160, 1, 120, 1, 0, 1, -1, 2], 192, 148),
            "strictly positive": ([160, 0, 120, 1, 0, 1, 0, 1], 192, 148),
            "negative width": ([-2, 1, 120, 1, 0, 1, 0, 1], 192, 148),
            "outside the image": ([160, 1, 120, 1, 40, 1, 0, 1], 192, 148),
            "zero width": ([0, 1, 120, 1, 0, 1, 0, 1], 192, 148),
            "overflows": ([2, 1, 2, 1, 0x7FFFFFFF, 3, 0, 1], 192, 148),
        }
        for why, (values, width, height) in cases.items():
            box = g.box("clap", struct.pack(">8I", *(v & 0xFFFFFFFF for v in values)))
            with self.subTest(why):
                self.assertIn(why.split()[-1], g.clap_refusal(box, width, height) or "")


class HeifTests(unittest.TestCase):
    def test_write_reads_back_the_same_items(self):
        first = g.Heif.read(still())
        second = g.Heif.read(first.write())
        self.assertEqual(first.primary, second.primary)
        self.assertEqual(first.items, second.items)
        self.assertEqual(sorted(first.refs), sorted(second.refs))

    def test_an_extent_past_the_data_is_refused(self):
        heif = g.Heif.read(still())
        data = g.patch_iloc_length(heif.write(), heif.primary, 4096)
        with self.assertRaises(ValueError):
            g.Heif.read(data)
        expected, _ = g.rule(data, {})
        self.assertEqual(g.MALFORMED, expected["exception"])


class RulingTests(unittest.TestCase):
    def test_the_fixture_decodes(self):
        self.assertEqual("decode", outcome(g.Heif.read(still())))

    def test_an_unknown_essential_property_is_unsupported(self):
        heif = g.Heif.read(still())
        heif.items[heif.primary]["props"].append((g.box("zzzz", b"\0"), True))
        self.assertEqual(g.UNSUPPORTED, outcome(heif))
        heif.items[heif.primary]["props"][-1] = (g.box("zzzz", b"\0"), False)
        self.assertEqual("decode", outcome(heif))

    def test_transforms_out_of_miaf_order_are_unsupported(self):
        heif = g.Heif.read(still())
        heif.items[heif.primary]["props"] += [(g.imir_box(0), True), (g.irot_box(1), True)]
        self.assertEqual(g.UNSUPPORTED, outcome(heif))

    def test_a_clap_libavif_refuses_is_malformed(self):
        width, height = g.ispe_of(g.Heif.read(still()), g.Heif.read(still()).primary)
        for values, want in (([width - 2, 1, height - 2, 1, 0, 1, 0, 1], "decode"),
                             ([width - 1, 1, height, 1, 0, 1, 0, 1], g.MALFORMED)):
            heif = g.Heif.read(still())
            heif.items[heif.primary]["props"].append((g.clap_box(values), True))
            with self.subTest(values=values):
                self.assertEqual(want, outcome(heif))

    def test_alpha_of_another_size_is_unsupported(self):
        heif = g.Heif.read(still())
        alpha = g.alpha_items(heif, heif.primary)[0]
        props = heif.items[alpha]["props"]
        at = next(i for i, (p, _) in enumerate(props) if p[4:8] == b"ispe")
        width, height = g.ispe_of(heif, alpha)
        props[at] = (g.ispe_box(width + 2, height), props[at][1])
        self.assertEqual(g.UNSUPPORTED, outcome(heif))

    def test_colour_comes_from_nclx_then_the_sequence_header(self):
        def ruled(nclx, sequence):
            heif = g.Heif.read(still())
            props = [(p, e) for p, e in heif.items[heif.primary]["props"] if p[4:8] != b"colr"]
            if nclx:
                props.append((g.box("colr", b"nclx" + struct.pack(">HHHB", *nclx)), False))
            heif.items[heif.primary]["props"] = props
            coded = {"record": {"sequence": {"operating_point_idc": 0, **sequence}, "frames": [{"unit": 0}]},
                     "error": None}
            found = {name: coded for name in payloads(heif)}
            expected, _ = g.rule(heif.write(), found)
            return expected.get("exception", expected["outcome"]), expected.get("warnings")

        described = {"color_description_present_flag": 1, "matrix_coefficients": 10, "color_range": 1}
        unsubsampled = {"subsampling_x": 0, "subsampling_y": 0}
        cases = {
            "nclx unspecified": ((2, 2, 2, 0x80), {}, ("decode", [])),
            "nclx constant luminance": ((9, 16, 10, 0x80), {}, (g.UNSUPPORTED, None)),
            "nclx overrides the header": ((1, 13, 1, 0), described, ("decode", [])),
            "header constant luminance": (None, described, (g.UNSUPPORTED, None)),
            "no description": (None, {"color_range": 0}, ("decode", ["heif.colour-unspecified"])),
            "YCgCo in limited range": ((2, 2, 8, 0), {}, (g.UNSUPPORTED, None)),
            "YCgCo-Re": ((2, 2, 16, 0x80), {}, (g.UNSUPPORTED, None)),
            "identity 4:2:0": ((1, 13, 0, 0x80), {"subsampling_x": 1, "subsampling_y": 1}, (g.UNSUPPORTED, None)),
            "identity 4:4:4": ((1, 13, 0, 0x80), unsubsampled, ("decode", [])),
        }
        for why, (nclx, sequence, want) in cases.items():
            with self.subTest(why):
                self.assertEqual(want, ruled(nclx, sequence))

    def test_an_inter_frame_and_layers_are_unsupported(self):
        inter = {"record": {"sequence": {"operating_point_idc": 0}, "frames": [{"unit": 0, "inter": True}]},
                 "error": None}
        layers = {"record": {"sequence": {"operating_point_idc": 0x301}, "frames": [{"unit": 0}]}, "error": None}
        self.assertEqual(g.UNSUPPORTED, g.rule_stream(inter)[0])
        self.assertEqual(g.UNSUPPORTED, g.rule_stream(layers)[0])
        self.assertIsNone(g.rule_stream(DECODES))

    def test_the_operating_point_selects_the_layers(self):
        # Operating points of three, two and one spatial layers; the enhancement layers' frames are inter frames,
        # dropped outside their operating point. One the sequence lacks selects 0, as libaom does.
        frames = [{"unit": 0, "spatial_id": 0}, {"unit": 0, "spatial_id": 1, "inter": True},
                  {"unit": 0, "spatial_id": 2, "inter": True}]
        layered = {"record": {"sequence": {"operating_point_idc": [0x701, 0x301, 0x101]}, "frames": frames},
                   "error": None}
        self.assertIsNone(g.rule_stream(layered, 2))
        for operating_point in (0, 1, 3):
            self.assertEqual(g.UNSUPPORTED, g.rule_stream(layered, operating_point)[0])


class LicenceTests(unittest.TestCase):
    README = """
### File [kodim03_yuv420_8bpc.avif](io/kodim03_yuv420_8bpc.avif)

License: released by the Eastman Kodak Company for unrestricted usage

### File [white_1x1.avif](white_1x1.avif)

License: [same as libavif](https://github.com/AOMediaCodec/libavif/blob/main/LICENSE)

## Files colors*_hdr_*.avif and colors*_sdr_srgb.avif

License: [same as libavif](https://github.com/AOMediaCodec/libavif/blob/main/LICENSE)

### File [arc_triomphe_extent1000_nullbyte_extent1310.avif](arc_triomphe_extent1000_nullbyte_extent1310.avif)

License: [Creative Commons Attribution-NonCommercial 2.5](https://creativecommons.org/licenses/by-nc/2.5/)

### File [cosmos1650_yuv444_10bpc_p3pq.avif](io/cosmos1650_yuv444_10bpc_p3pq.avif)

License: [Creative Commons Attribution license (reuse allowed)](https://creativecommons.org/licenses/by/3.0/legalcode)
"""

    def test_readme_entries_become_licence_ids(self):
        table = g.libavif_licences(self.README)
        self.assertEqual("Kodak-unrestricted", g.licence_for("kodim03_yuv420_8bpc.avif", table))
        self.assertEqual("BSD-2-Clause", g.licence_for("white_1x1.avif", table))
        self.assertEqual("CC-BY-3.0", g.licence_for("cosmos1650_yuv444_10bpc_p3pq.avif", table))
        self.assertEqual("BSD-2-Clause", g.licence_for("colors_hdr_p3.avif", table))
        self.assertEqual("CC-BY-NC-2.5", g.licence_for("arc_triomphe_extent1000_nullbyte_extent1310.avif", table))
        self.assertTrue(g.licence_for("not_listed.avif", table).startswith("unknown"))

    def test_only_allowlisted_licences_are_committable(self):
        self.assertTrue(g.committable("CC-BY-SA-4.0"))
        for licence in ("CC-BY-NC-2.5", "CC-BY-NC-ND-4.0", "unknown: no README entry"):
            self.assertFalse(g.committable(licence))


if __name__ == "__main__":
    unittest.main()
