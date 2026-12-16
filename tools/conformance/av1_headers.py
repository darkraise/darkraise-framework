"""AV1 sequence and frame headers for the AVIF decode corpus: reads them into records, rewrites them into composed
streams, wraps payloads in IVF and extracts the AV1 payloads of an AVIF file.

    python3 tools/conformance/av1_headers.py read FILE                 print FILE's record as JSON
    python3 tools/conformance/av1_headers.py ivf --out OUT.ivf FILE...  one temporal unit per FILE, in IVF
    python3 tools/conformance/av1_headers.py extract FILE.avif --out DIR
    python3 tools/conformance/av1_headers.py compose RECIPE.json --out OUT.ivf

FILE is an IVF file (one temporal unit per IVF frame) or low-overhead OBUs (one temporal unit, an item's or sample's
payload). A record is {"sequence": {...}, "frames": [...]}: the sequence header's and each frame header's syntax
elements and derived variables under the AV1 specification's names (AV1 Bitstream & Decoding Process Specification,
sections 5.5 and 5.9; coded values as coded, so cdef_*_sec_strength is the two-bit value), one frame entry per frame
header with its unit, OBU index and tile group count. Frame headers are
read in full for key and intra-only frames and for show_existing_frame; an inter frame's entry stops after frame_type
with "inter": true, as the decoder under test refuses it.

The syntax is written once (Syntax) and run either way: reading fills a dict, writing emits the dict's values, so a
composed header is the parsed one with some values changed, written by the same code. Derived variables are set in
both directions.

extract writes each av01 item's payload as item-<id>.obu (its extents joined) and each track's samples as
track-<id>-<n>.obu, and prints a JSON list of what it wrote.

A recipe: {"units": [[step, ...], ...]}, each unit one temporal unit of the output; a step is
  {"frame": PATH, "unit": U}                              the frame of PATH's unit U as it is
  {"frame": PATH, "unit": U, "hidden": MASK}              that key frame as a hidden intra-only frame (show_frame 0,
                                                          showable_frame 1, error_resilient_mode 0) refreshing MASK
  {"show_existing": SLOT}                                 a frame header OBU showing reference slot SLOT
and a frame step may add "loop_filter_deltas": {"ref": [8 values or null], "mode": [2 values or null]} (sets
loop_filter_delta_enabled and update) and "segment_features": {"<segment>": {"<feature>": value}} (on a frame whose
segmentation is enabled; refused when it would change LastActiveSegId, SegIdPreSkip or a segment's losslessness, which
would change how the tiles parse). Every frame's sequence header must be the same; the first unit carries it.
"""

import argparse
import json
import os
import struct
import sys

OBU_SEQUENCE_HEADER, OBU_TEMPORAL_DELIMITER, OBU_FRAME_HEADER, OBU_TILE_GROUP = 1, 2, 3, 4
OBU_METADATA, OBU_FRAME, OBU_REDUNDANT_FRAME_HEADER, OBU_TILE_LIST, OBU_PADDING = 5, 6, 7, 8, 15
KEY_FRAME, INTER_FRAME, INTRA_ONLY_FRAME, SWITCH_FRAME = 0, 1, 2, 3
SELECT = 2
PRIMARY_REF_NONE = 7
ALL_FRAMES = 255
SEG_LVL_REF_FRAME = 5
SEGMENTATION_FEATURE_BITS = (8, 6, 6, 6, 6, 3, 0, 0)
SEGMENTATION_FEATURE_SIGNED = (1, 1, 1, 1, 1, 0, 0, 0)
SEGMENTATION_FEATURE_MAX = (255, 63, 63, 63, 63, 7, 0, 0)
REMAP_LR_TYPE = (0, 3, 1, 2)  # RESTORE_NONE, RESTORE_SWITCHABLE, RESTORE_WIENER, RESTORE_SGRPROJ
DEFAULT_REF_DELTAS = (1, 0, 0, 0, -1, 0, -1, -1)
MAX_TILE_WIDTH, MAX_TILE_AREA, MAX_TILE_COLS, MAX_TILE_ROWS = 4096, 4096 * 2304, 64, 64


class HeaderError(Exception):
    pass


class BitReader:
    def __init__(self, data, position=0):
        self.data = data
        self.position = position  # in bits

    def bits(self, n):
        value = 0
        for _ in range(n):
            byte = self.position >> 3
            if byte >= len(self.data):
                raise HeaderError("the header runs past its OBU")
            value = (value << 1) | ((self.data[byte] >> (7 - (self.position & 7))) & 1)
            self.position += 1
        return value


class BitWriter:
    def __init__(self):
        self.out = []

    @property
    def position(self):
        return len(self.out)

    def bits(self, n, value):
        if value < 0 or value >= (1 << n) and n > 0 or (n == 0 and value != 0):
            raise HeaderError(f"{value} does not fit in {n} bits")
        for i in range(n - 1, -1, -1):
            self.out.append((value >> i) & 1)

    def bytes(self):
        padded = self.out + [0] * (-len(self.out) % 8)
        return bytes(int("".join(map(str, padded[i:i + 8])), 2) for i in range(0, len(padded), 8))


class Syntax:
    """The header syntax over a dict: read() fills it from bits, write() emits it."""

    def __init__(self, values, reader=None, writer=None):
        self.v = values
        self.reader = reader
        self.writer = writer

    # -- elements -------------------------------------------------------------------------------------------------
    def f(self, name, n, index=None):
        if self.reader is not None:
            value = self.reader.bits(n)
            self._store(name, index, value)
            return value
        value = self._load(name, index)
        self.writer.bits(n, value)
        return value

    def su(self, name, n, index=None):
        if self.reader is not None:
            value = self.reader.bits(n)
            if value & (1 << (n - 1)):
                value -= 1 << n
            self._store(name, index, value)
            return value
        value = self._load(name, index)
        self.writer.bits(n, value & ((1 << n) - 1))
        return value

    def ns(self, name, n, index=None):
        w = n.bit_length()
        m = (1 << w) - n
        if self.reader is not None:
            v = self.reader.bits(w - 1)
            if v >= m:
                v = (v << 1) - m + self.reader.bits(1)
            self._store(name, index, v)
            return v
        v = self._load(name, index)
        if v < m:
            self.writer.bits(w - 1, v)
        else:
            t = v + m
            self.writer.bits(w - 1, t >> 1)
            self.writer.bits(1, t & 1)
        return v

    def uvlc(self, name):
        if self.reader is not None:
            leading = 0
            while self.reader.bits(1) == 0:
                leading += 1
                if leading >= 32:
                    raise HeaderError("uvlc() is too long")
            value = self.reader.bits(leading) + (1 << leading) - 1
            self.v[name] = value
            return value
        value = self.v[name] + 1
        leading = value.bit_length() - 1
        self.writer.bits(leading, 0)
        self.writer.bits(1, 1)
        self.writer.bits(leading, value - (1 << leading))
        return self.v[name]

    def set(self, name, value, index=None):
        self._store(name, index, value)
        return value

    def get(self, name, default=None):
        return self.v.get(name, default)

    def _store(self, name, index, value):
        if index is None:
            self.v[name] = value
            return
        array = self.v.setdefault(name, [])
        while len(array) <= index:
            array.append(None)
        array[index] = value

    def _load(self, name, index):
        if name not in self.v:
            raise HeaderError(f"no value for {name}")
        return self.v[name] if index is None else self.v[name][index]

    # -- sequence header (5.5) ------------------------------------------------------------------------------------
    def sequence_header(self):
        f, s = self.f, self.set
        f("seq_profile", 3)
        f("still_picture", 1)
        reduced = f("reduced_still_picture_header", 1)
        if reduced:
            for name in ("timing_info_present_flag", "decoder_model_info_present_flag",
                         "initial_display_delay_present_flag", "operating_points_cnt_minus_1"):
                s(name, 0)
            s("operating_point_idc", 0, 0)
            f("seq_level_idx", 5, 0)
            s("seq_tier", 0, 0)
            s("decoder_model_present_for_this_op", 0, 0)
            s("initial_display_delay_present_for_this_op", 0, 0)
        else:
            if f("timing_info_present_flag", 1):
                f("num_units_in_display_tick", 32)
                f("time_scale", 32)
                if f("equal_picture_interval", 1):
                    self.uvlc("num_ticks_per_picture_minus_1")
                if f("decoder_model_info_present_flag", 1):
                    f("buffer_delay_length_minus_1", 5)
                    f("num_units_in_decoding_tick", 32)
                    f("buffer_removal_time_length_minus_1", 5)
                    f("frame_presentation_time_length_minus_1", 5)
            else:
                s("decoder_model_info_present_flag", 0)
            f("initial_display_delay_present_flag", 1)
            for i in range(f("operating_points_cnt_minus_1", 5) + 1):
                f("operating_point_idc", 12, i)
                if f("seq_level_idx", 5, i) > 7:
                    f("seq_tier", 1, i)
                else:
                    s("seq_tier", 0, i)
                if self.v["decoder_model_info_present_flag"]:
                    if f("decoder_model_present_for_this_op", 1, i):
                        n = self.v["buffer_delay_length_minus_1"] + 1
                        f("decoder_buffer_delay", n, i)
                        f("encoder_buffer_delay", n, i)
                        f("low_delay_mode_flag", 1, i)
                else:
                    s("decoder_model_present_for_this_op", 0, i)
                if self.v["initial_display_delay_present_flag"]:
                    if f("initial_display_delay_present_for_this_op", 1, i):
                        f("initial_display_delay_minus_1", 4, i)
        wbits = f("frame_width_bits_minus_1", 4) + 1
        hbits = f("frame_height_bits_minus_1", 4) + 1
        f("max_frame_width_minus_1", wbits)
        f("max_frame_height_minus_1", hbits)
        if reduced:
            s("frame_id_numbers_present_flag", 0)
        elif f("frame_id_numbers_present_flag", 1):
            f("delta_frame_id_length_minus_2", 4)
            f("additional_frame_id_length_minus_1", 3)
        f("use_128x128_superblock", 1)
        f("enable_filter_intra", 1)
        f("enable_intra_edge_filter", 1)
        if reduced:
            for name in ("enable_interintra_compound", "enable_masked_compound", "enable_warped_motion",
                         "enable_dual_filter", "enable_order_hint", "enable_jnt_comp", "enable_ref_frame_mvs"):
                s(name, 0)
            s("seq_force_screen_content_tools", SELECT)
            s("seq_force_integer_mv", SELECT)
            s("OrderHintBits", 0)
        else:
            for name in ("enable_interintra_compound", "enable_masked_compound", "enable_warped_motion",
                         "enable_dual_filter", "enable_order_hint"):
                f(name, 1)
            if self.v["enable_order_hint"]:
                f("enable_jnt_comp", 1)
                f("enable_ref_frame_mvs", 1)
            else:
                s("enable_jnt_comp", 0)
                s("enable_ref_frame_mvs", 0)
            if f("seq_choose_screen_content_tools", 1):
                s("seq_force_screen_content_tools", SELECT)
            else:
                f("seq_force_screen_content_tools", 1)
            if self.v["seq_force_screen_content_tools"] > 0:
                if f("seq_choose_integer_mv", 1):
                    s("seq_force_integer_mv", SELECT)
                else:
                    f("seq_force_integer_mv", 1)
            else:
                s("seq_force_integer_mv", SELECT)
            if self.v["enable_order_hint"]:
                s("OrderHintBits", f("order_hint_bits_minus_1", 3) + 1)
            else:
                s("OrderHintBits", 0)
        f("enable_superres", 1)
        f("enable_cdef", 1)
        f("enable_restoration", 1)
        self.color_config()
        f("film_grain_params_present", 1)

    def color_config(self):
        f, s, v = self.f, self.set, self.v
        high = f("high_bitdepth", 1)
        if v["seq_profile"] == 2 and high:
            s("BitDepth", 12 if f("twelve_bit", 1) else 10)
        else:
            s("BitDepth", 10 if high else 8)
        mono = s("mono_chrome", 0) if v["seq_profile"] == 1 else f("mono_chrome", 1)
        s("NumPlanes", 1 if mono else 3)
        if f("color_description_present_flag", 1):
            f("color_primaries", 8)
            f("transfer_characteristics", 8)
            f("matrix_coefficients", 8)
        else:
            s("color_primaries", 2)
            s("transfer_characteristics", 2)
            s("matrix_coefficients", 2)
        if mono:
            f("color_range", 1)
            s("subsampling_x", 1)
            s("subsampling_y", 1)
            s("chroma_sample_position", 0)
            s("separate_uv_delta_q", 0)
            return
        if v["color_primaries"] == 1 and v["transfer_characteristics"] == 13 and v["matrix_coefficients"] == 0:
            s("color_range", 1)
            s("subsampling_x", 0)
            s("subsampling_y", 0)
        else:
            f("color_range", 1)
            if v["seq_profile"] == 0:
                s("subsampling_x", 1)
                s("subsampling_y", 1)
            elif v["seq_profile"] == 1:
                s("subsampling_x", 0)
                s("subsampling_y", 0)
            elif v["BitDepth"] == 12:
                if f("subsampling_x", 1):
                    f("subsampling_y", 1)
                else:
                    s("subsampling_y", 0)
            else:
                s("subsampling_x", 1)
                s("subsampling_y", 0)
            if v["subsampling_x"] and v["subsampling_y"]:
                f("chroma_sample_position", 2)
        f("separate_uv_delta_q", 1)

    # -- frame header (5.9) ---------------------------------------------------------------------------------------
    def uncompressed_header(self, seq, refs, temporal_id=0, spatial_id=0):
        """refs: the eight reference slots' saved state ({"frame_type", "showable_frame", "film_grain"} or None)."""
        f, s, v = self.f, self.set, self.v
        id_len = 0
        if seq["frame_id_numbers_present_flag"]:
            id_len = seq["additional_frame_id_length_minus_1"] + seq["delta_frame_id_length_minus_2"] + 3
        if seq["reduced_still_picture_header"]:
            s("show_existing_frame", 0)
            s("frame_type", KEY_FRAME)
            s("FrameIsIntra", 1)
            s("show_frame", 1)
            s("showable_frame", 0)
            s("error_resilient_mode", 1)
        else:
            if f("show_existing_frame", 1):
                slot = f("frame_to_show_map_idx", 3)
                if seq["decoder_model_info_present_flag"] and not seq.get("equal_picture_interval", 0):
                    f("frame_presentation_time", seq["frame_presentation_time_length_minus_1"] + 1)
                s("refresh_frame_flags", 0)
                if seq["frame_id_numbers_present_flag"]:
                    f("display_frame_id", id_len)
                saved = refs[slot]
                if saved is None:
                    raise HeaderError(f"show_existing_frame shows the empty slot {slot}")
                s("frame_type", saved["frame_type"])
                if saved["frame_type"] == KEY_FRAME:
                    s("refresh_frame_flags", ALL_FRAMES)
                if seq["film_grain_params_present"]:
                    s("film_grain_params", saved["film_grain"])
                return
            frame_type = f("frame_type", 2)
            intra = s("FrameIsIntra", int(frame_type in (KEY_FRAME, INTRA_ONLY_FRAME)))
            show = f("show_frame", 1)
            if show and seq["decoder_model_info_present_flag"] and not seq.get("equal_picture_interval", 0):
                f("frame_presentation_time", seq["frame_presentation_time_length_minus_1"] + 1)
            if show:
                s("showable_frame", int(frame_type != KEY_FRAME))
            else:
                f("showable_frame", 1)
            if frame_type == SWITCH_FRAME or (frame_type == KEY_FRAME and show):
                s("error_resilient_mode", 1)
            else:
                f("error_resilient_mode", 1)
            if not intra:
                s("inter", True)
                return
        frame_type, show = v["frame_type"], v["show_frame"]
        f("disable_cdf_update", 1)
        if seq["seq_force_screen_content_tools"] == SELECT:
            f("allow_screen_content_tools", 1)
        else:
            s("allow_screen_content_tools", seq["seq_force_screen_content_tools"])
        if v["allow_screen_content_tools"] and seq["seq_force_integer_mv"] == SELECT:
            f("force_integer_mv", 1)
        else:
            s("force_integer_mv", seq["seq_force_integer_mv"] if v["allow_screen_content_tools"] else 0)
        s("ForceIntegerMv", 1)  # FrameIsIntra overrides the coded force_integer_mv, which the record keeps
        if seq["frame_id_numbers_present_flag"]:
            f("current_frame_id", id_len)
        else:
            s("current_frame_id", 0)
        if seq["reduced_still_picture_header"]:
            s("frame_size_override_flag", 0)
        else:
            f("frame_size_override_flag", 1)
        f("order_hint", seq["OrderHintBits"])
        s("primary_ref_frame", PRIMARY_REF_NONE)
        if seq["decoder_model_info_present_flag"]:
            if f("buffer_removal_time_present_flag", 1):
                for op in range(seq["operating_points_cnt_minus_1"] + 1):
                    if seq["decoder_model_present_for_this_op"][op]:
                        idc = seq["operating_point_idc"][op]
                        if idc == 0 or ((idc >> temporal_id) & 1 and (idc >> (spatial_id + 8)) & 1):
                            f("buffer_removal_time", seq["buffer_removal_time_length_minus_1"] + 1, op)
        s("allow_intrabc", 0)
        if frame_type == KEY_FRAME and show:
            s("refresh_frame_flags", ALL_FRAMES)
        else:
            f("refresh_frame_flags", 8)
        if v["refresh_frame_flags"] != ALL_FRAMES and v["error_resilient_mode"] and seq["enable_order_hint"]:
            for i in range(8):
                f("ref_order_hint", seq["OrderHintBits"], i)
        self.frame_size(seq)
        self.render_size()
        if v["allow_screen_content_tools"] and v["UpscaledWidth"] == v["FrameWidth"]:
            f("allow_intrabc", 1)
        if seq["reduced_still_picture_header"] or v["disable_cdf_update"]:
            s("disable_frame_end_update_cdf", 1)
        else:
            f("disable_frame_end_update_cdf", 1)
        self.tile_info(seq)
        self.quantization_params(seq)
        self.segmentation_params()
        s("delta_q_res", 0)
        s("delta_q_present", 0)
        if v["base_q_idx"] > 0:
            f("delta_q_present", 1)
        if v["delta_q_present"]:
            f("delta_q_res", 2)
        s("delta_lf_present", 0)
        s("delta_lf_res", 0)
        s("delta_lf_multi", 0)
        if v["delta_q_present"]:
            if not v["allow_intrabc"]:
                f("delta_lf_present", 1)
            if v["delta_lf_present"]:
                f("delta_lf_res", 2)
                f("delta_lf_multi", 1)
        lossless = [int(qindex(v, segment) == 0 and v["DeltaQYDc"] == 0 and v["DeltaQUAc"] == 0
                        and v["DeltaQUDc"] == 0 and v["DeltaQVAc"] == 0 and v["DeltaQVDc"] == 0)
                    for segment in range(8)]
        s("LosslessArray", lossless)
        s("CodedLossless", int(all(lossless)))
        s("AllLossless", int(v["CodedLossless"] and v["FrameWidth"] == v["UpscaledWidth"]))
        self.loop_filter_params(seq)
        self.cdef_params(seq)
        self.lr_params(seq)
        if v["CodedLossless"]:
            s("TxMode", "ONLY_4X4")
        else:
            s("TxMode", "TX_MODE_SELECT" if f("tx_mode_select", 1) else "TX_MODE_LARGEST")
        s("reference_select", 0)
        s("skip_mode_present", 0)
        s("allow_warped_motion", 0)
        f("reduced_tx_set", 1)
        self.film_grain_params(seq)

    def frame_size(self, seq):
        f, s, v = self.f, self.set, self.v
        if v["frame_size_override_flag"]:
            f("frame_width_minus_1", seq["frame_width_bits_minus_1"] + 1)
            f("frame_height_minus_1", seq["frame_height_bits_minus_1"] + 1)
        else:
            s("frame_width_minus_1", seq["max_frame_width_minus_1"])
            s("frame_height_minus_1", seq["max_frame_height_minus_1"])
        s("FrameWidth", v["frame_width_minus_1"] + 1)
        s("FrameHeight", v["frame_height_minus_1"] + 1)
        if seq["enable_superres"]:
            f("use_superres", 1)
        else:
            s("use_superres", 0)
        if v["use_superres"]:
            s("SuperresDenom", f("coded_denom", 3) + 9)
        else:
            s("SuperresDenom", 8)
        s("UpscaledWidth", v["FrameWidth"])
        s("FrameWidth", (v["UpscaledWidth"] * 8 + v["SuperresDenom"] // 2) // v["SuperresDenom"])
        s("MiCols", 2 * ((v["FrameWidth"] + 7) >> 3))
        s("MiRows", 2 * ((v["FrameHeight"] + 7) >> 3))

    def render_size(self):
        f, s, v = self.f, self.set, self.v
        if f("render_and_frame_size_different", 1):
            s("RenderWidth", f("render_width_minus_1", 16) + 1)
            s("RenderHeight", f("render_height_minus_1", 16) + 1)
        else:
            s("RenderWidth", v["UpscaledWidth"])
            s("RenderHeight", v["FrameHeight"])

    def tile_info(self, seq):
        f, s, v = self.f, self.set, self.v
        big = seq["use_128x128_superblock"]
        sb_cols = (v["MiCols"] + 31) >> 5 if big else (v["MiCols"] + 15) >> 4
        sb_rows = (v["MiRows"] + 31) >> 5 if big else (v["MiRows"] + 15) >> 4
        sb_shift = 5 if big else 4
        sb_size = sb_shift + 2
        max_tile_width_sb = MAX_TILE_WIDTH >> sb_size
        max_tile_area_sb = MAX_TILE_AREA >> (2 * sb_size)
        min_log2_tile_cols = tile_log2(max_tile_width_sb, sb_cols)
        max_log2_tile_cols = tile_log2(1, min(sb_cols, MAX_TILE_COLS))
        max_log2_tile_rows = tile_log2(1, min(sb_rows, MAX_TILE_ROWS))
        min_log2_tiles = max(min_log2_tile_cols, tile_log2(max_tile_area_sb, sb_rows * sb_cols))
        col_starts, row_starts = [], []
        if f("uniform_tile_spacing_flag", 1):
            cols_log2 = min_log2_tile_cols
            increments = 0
            while cols_log2 < max_log2_tile_cols:
                if not f("increment_tile_cols_log2", 1, increments):
                    break
                increments += 1
                cols_log2 += 1
            width_sb = (sb_cols + (1 << cols_log2) - 1) >> cols_log2
            col_starts = [start << sb_shift for start in range(0, sb_cols, width_sb)]
            rows_log2 = max(min_log2_tiles - cols_log2, 0)
            increments = 0
            while rows_log2 < max_log2_tile_rows:
                if not f("increment_tile_rows_log2", 1, increments):
                    break
                increments += 1
                rows_log2 += 1
            height_sb = (sb_rows + (1 << rows_log2) - 1) >> rows_log2
            row_starts = [start << sb_shift for start in range(0, sb_rows, height_sb)]
        else:
            widest = start = i = 0
            while start < sb_cols:
                col_starts.append(start << sb_shift)
                size = self.ns("width_in_sbs_minus_1", min(sb_cols - start, max_tile_width_sb), i) + 1
                widest = max(widest, size)
                start += size
                i += 1
            cols_log2 = tile_log2(1, len(col_starts))
            area = (sb_rows * sb_cols) >> (min_log2_tiles + 1) if min_log2_tiles > 0 else sb_rows * sb_cols
            max_tile_height_sb = max(area // widest, 1)
            start = i = 0
            while start < sb_rows:
                row_starts.append(start << sb_shift)
                start += self.ns("height_in_sbs_minus_1", min(sb_rows - start, max_tile_height_sb), i) + 1
                i += 1
            rows_log2 = tile_log2(1, len(row_starts))
        s("TileColsLog2", cols_log2)
        s("TileRowsLog2", rows_log2)
        s("TileCols", len(col_starts))
        s("TileRows", len(row_starts))
        s("MiColStarts", col_starts + [v["MiCols"]])
        s("MiRowStarts", row_starts + [v["MiRows"]])
        if cols_log2 > 0 or rows_log2 > 0:
            f("context_update_tile_id", rows_log2 + cols_log2)
            f("tile_size_bytes_minus_1", 2)
        else:
            s("context_update_tile_id", 0)

    def read_delta_q(self, name):
        if self.f(name + "_coded", 1):
            return self.su(name, 7)
        return self.set(name, 0)

    def quantization_params(self, seq):
        f, s, v = self.f, self.set, self.v
        f("base_q_idx", 8)
        self.read_delta_q("DeltaQYDc")
        if seq["NumPlanes"] > 1:
            if seq["separate_uv_delta_q"]:
                f("diff_uv_delta", 1)
            else:
                s("diff_uv_delta", 0)
            self.read_delta_q("DeltaQUDc")
            self.read_delta_q("DeltaQUAc")
            if v["diff_uv_delta"]:
                self.read_delta_q("DeltaQVDc")
                self.read_delta_q("DeltaQVAc")
            else:
                s("DeltaQVDc", v["DeltaQUDc"])
                s("DeltaQVAc", v["DeltaQUAc"])
        else:
            for name in ("DeltaQUDc", "DeltaQUAc", "DeltaQVDc", "DeltaQVAc"):
                s(name, 0)
        if f("using_qmatrix", 1):
            f("qm_y", 4)
            f("qm_u", 4)
            if seq["separate_uv_delta_q"]:
                f("qm_v", 4)
            else:
                s("qm_v", v["qm_u"])

    def segmentation_params(self):
        f, s, v = self.f, self.set, self.v
        enabled = [[0] * 8 for _ in range(8)]
        data = [[0] * 8 for _ in range(8)]
        if f("segmentation_enabled", 1):
            s("segmentation_update_map", 1)
            s("segmentation_temporal_update", 0)
            s("segmentation_update_data", 1)
            for i in range(8):
                for j in range(8):
                    if f("feature_enabled", 1, i * 8 + j):
                        enabled[i][j] = 1
                        bits, limit = SEGMENTATION_FEATURE_BITS[j], SEGMENTATION_FEATURE_MAX[j]
                        if SEGMENTATION_FEATURE_SIGNED[j]:
                            value = self.su("feature_value", 1 + bits, i * 8 + j)
                            data[i][j] = max(-limit, min(limit, value))
                        else:
                            value = f("feature_value", bits, i * 8 + j)
                            data[i][j] = max(0, min(limit, value))
                    else:
                        s("feature_value", 0, i * 8 + j)
        s("FeatureEnabled", enabled)
        s("FeatureData", data)
        last, pre_skip = 0, 0
        for i in range(8):
            for j in range(8):
                if enabled[i][j]:
                    last = i
                    if j >= SEG_LVL_REF_FRAME:
                        pre_skip = 1
        s("LastActiveSegId", last)
        s("SegIdPreSkip", pre_skip)

    def loop_filter_params(self, seq):
        f, s, v = self.f, self.set, self.v
        if v["CodedLossless"] or v["allow_intrabc"]:
            s("loop_filter_level", [0, 0, 0, 0])
            s("loop_filter_ref_deltas", list(DEFAULT_REF_DELTAS))
            s("loop_filter_mode_deltas", [0, 0])
            return
        f("loop_filter_level", 6, 0)
        f("loop_filter_level", 6, 1)
        if seq["NumPlanes"] > 1 and (v["loop_filter_level"][0] or v["loop_filter_level"][1]):
            f("loop_filter_level", 6, 2)
            f("loop_filter_level", 6, 3)
        f("loop_filter_sharpness", 3)
        if self.reader is not None:
            v.setdefault("loop_filter_ref_deltas", list(DEFAULT_REF_DELTAS))
            v.setdefault("loop_filter_mode_deltas", [0, 0])
        if f("loop_filter_delta_enabled", 1) and f("loop_filter_delta_update", 1):
            for i in range(8):
                if f("update_ref_delta", 1, i):
                    self.su("loop_filter_ref_deltas", 7, i)
            for i in range(2):
                if f("update_mode_delta", 1, i):
                    self.su("loop_filter_mode_deltas", 7, i)

    def cdef_params(self, seq):
        f, s, v = self.f, self.set, self.v
        if v["CodedLossless"] or v["allow_intrabc"] or not seq["enable_cdef"]:
            s("cdef_bits", 0)
            s("CdefDamping", 3)
            return
        s("CdefDamping", f("cdef_damping_minus_3", 2) + 3)
        for i in range(1 << f("cdef_bits", 2)):
            f("cdef_y_pri_strength", 4, i)
            f("cdef_y_sec_strength", 2, i)
            if seq["NumPlanes"] > 1:
                f("cdef_uv_pri_strength", 4, i)
                f("cdef_uv_sec_strength", 2, i)

    def lr_params(self, seq):
        f, s, v = self.f, self.set, self.v
        if v["AllLossless"] or v["allow_intrabc"] or not seq["enable_restoration"]:
            s("FrameRestorationType", [0] * seq["NumPlanes"])
            s("UsesLr", 0)
            return
        types, uses, chroma = [], 0, 0
        for i in range(seq["NumPlanes"]):
            types.append(REMAP_LR_TYPE[f("lr_type", 2, i)])
            if types[-1]:
                uses = 1
                chroma |= i > 0
        s("FrameRestorationType", types)
        s("UsesLr", uses)
        if not uses:
            return
        if seq["use_128x128_superblock"]:
            shift = f("lr_unit_shift", 1) + 1
        else:
            shift = f("lr_unit_shift", 1)
            if shift:
                shift += f("lr_unit_extra_shift", 1)
        uv_shift = 0
        if seq["subsampling_x"] and seq["subsampling_y"] and chroma:
            uv_shift = f("lr_uv_shift", 1)
        size = 256 >> (2 - shift)
        s("LoopRestorationSize", [size, size >> uv_shift, size >> uv_shift])

    def film_grain_params(self, seq):
        f, s, v = self.f, self.set, self.v
        if not seq["film_grain_params_present"] or (not v["show_frame"] and not v["showable_frame"]):
            s("film_grain_params", None)
            return
        if self.reader is not None:
            grain = {}
        else:
            grain = v["film_grain_params"] or {"apply_grain": 0}
        inner = Syntax(grain, self.reader, self.writer)
        v["film_grain_params"] = grain
        if not inner.f("apply_grain", 1):
            return
        g, gs = inner.f, inner.set
        g("grain_seed", 16)
        gs("update_grain", 1)
        for i in range(g("num_y_points", 4)):
            g("point_y_value", 8, i)
            g("point_y_scaling", 8, i)
        if seq["mono_chrome"]:
            gs("chroma_scaling_from_luma", 0)
        else:
            g("chroma_scaling_from_luma", 1)
        if (seq["mono_chrome"] or grain["chroma_scaling_from_luma"]
                or (seq["subsampling_x"] == 1 and seq["subsampling_y"] == 1 and grain["num_y_points"] == 0)):
            gs("num_cb_points", 0)
            gs("num_cr_points", 0)
        else:
            for i in range(g("num_cb_points", 4)):
                g("point_cb_value", 8, i)
                g("point_cb_scaling", 8, i)
            for i in range(g("num_cr_points", 4)):
                g("point_cr_value", 8, i)
                g("point_cr_scaling", 8, i)
        g("grain_scaling_minus_8", 2)
        lag = g("ar_coeff_lag", 2)
        luma = 2 * lag * (lag + 1)
        chroma = luma
        if grain["num_y_points"]:
            chroma = luma + 1
            for i in range(luma):
                g("ar_coeffs_y_plus_128", 8, i)
        if grain["chroma_scaling_from_luma"] or grain["num_cb_points"]:
            for i in range(chroma):
                g("ar_coeffs_cb_plus_128", 8, i)
        if grain["chroma_scaling_from_luma"] or grain["num_cr_points"]:
            for i in range(chroma):
                g("ar_coeffs_cr_plus_128", 8, i)
        g("ar_coeff_shift_minus_6", 2)
        g("grain_scale_shift", 2)
        if grain["num_cb_points"]:
            g("cb_mult", 8)
            g("cb_luma_mult", 8)
            g("cb_offset", 9)
        if grain["num_cr_points"]:
            g("cr_mult", 8)
            g("cr_luma_mult", 8)
            g("cr_offset", 9)
        g("overlap_flag", 1)
        g("clip_to_restricted_range", 1)


def tile_log2(block, target):
    k = 0
    while (block << k) < target:
        k += 1
    return k


def qindex(v, segment):
    """get_qindex(1, segment): the segment's ALT_Q applied to base_q_idx."""
    if v["FeatureEnabled"][segment][0]:
        return max(0, min(255, v["base_q_idx"] + v["FeatureData"][segment][0]))
    return v["base_q_idx"]


# -- OBUs ---------------------------------------------------------------------------------------------------------

def read_leb128(data, at):
    value = 0
    for i in range(8):
        if at + i >= len(data):
            raise HeaderError("leb128() runs past the data")
        byte = data[at + i]
        value |= (byte & 0x7F) << (7 * i)
        if not byte & 0x80:
            return value, at + i + 1
    raise HeaderError("leb128() is longer than eight bytes")


def leb128(value):
    out = bytearray()
    while True:
        byte = value & 0x7F
        value >>= 7
        out.append(byte | (0x80 if value else 0))
        if not value:
            return bytes(out)


def split_obus(data):
    """Each OBU of a temporal unit as {"type", "temporal_id", "spatial_id", "payload"}; every OBU must carry a size
    except the last."""
    obus, at = [], 0
    while at < len(data):
        header = data[at]
        if header & 0x80:
            raise HeaderError("obu_forbidden_bit is set")
        kind, extension, has_size = (header >> 3) & 15, (header >> 2) & 1, (header >> 1) & 1
        at += 1
        temporal_id = spatial_id = 0
        if extension:
            if at >= len(data):
                raise HeaderError("the OBU extension runs past the data")
            temporal_id, spatial_id = data[at] >> 5, (data[at] >> 3) & 3
            at += 1
        if has_size:
            size, at = read_leb128(data, at)
        else:
            size = len(data) - at
        if size > len(data) - at:
            raise HeaderError("an OBU runs past the data")
        obus.append({"type": kind, "extension": extension, "temporal_id": temporal_id, "spatial_id": spatial_id,
                     "payload": bytes(data[at:at + size])})
        at += size
    return obus


def obu(kind, payload, temporal_id=0, spatial_id=0, extension=False):
    header = bytes([(kind << 3) | (4 if extension else 0) | 2])
    if extension:
        header += bytes([(temporal_id << 5) | (spatial_id << 3)])
    return header + leb128(len(payload)) + payload


def read_units(path):
    """A file's temporal units: an IVF file's frames, else the whole file as one."""
    with open(path, "rb") as f:
        data = f.read()
    if data[:4] == b"DKIF":
        header = struct.unpack_from("<H", data, 6)[0]
        units, at = [], header
        while at + 12 <= len(data):
            size = struct.unpack_from("<I", data, at)[0]
            if size > len(data) - at - 12:
                raise HeaderError("an IVF frame runs past the end")
            units.append(data[at + 12:at + 12 + size])
            at += 12 + size
        return units
    return [data]


def write_ivf(path, units, width, height):
    with open(path, "wb") as f:
        f.write(b"DKIF" + struct.pack("<HH4sHHIIII", 0, 32, b"AV01", width, height, 30, 1, len(units), 0))
        for pts, unit in enumerate(units):
            f.write(struct.pack("<IQ", len(unit), pts) + unit)


def parse_sequence(payload):
    values = {}
    Syntax(values, reader=BitReader(payload)).sequence_header()
    return values


def write_sequence(values):
    writer = BitWriter()
    Syntax(dict(values), writer=writer).sequence_header()
    return trailing(writer)


def trailing(writer):
    writer.bits(1, 1)
    while writer.position % 8:
        writer.bits(1, 0)
    return writer.bytes()


def tile_group(header, payload, start):
    """Counts a tile group of the frame; returns the frame while tiles remain, None after its last tile."""
    tiles = header["TileCols"] * header["TileRows"]
    end = tiles - 1
    if tiles > 1:
        reader = BitReader(payload, start * 8)
        if reader.bits(1):
            tile_bits = header["TileColsLog2"] + header["TileRowsLog2"]
            reader.bits(tile_bits)
            end = reader.bits(tile_bits)
    header["tile_groups"] += 1
    return None if end == tiles - 1 else header


def refresh(refs, header):
    for slot in range(8):
        if header["refresh_frame_flags"] >> slot & 1:
            refs[slot] = {"frame_type": header["frame_type"], "showable_frame": header.get("showable_frame", 0),
                          "film_grain": header.get("film_grain_params")}


def read_record(path):
    """The record of every temporal unit of a file (see the module's docstring)."""
    record = {"sequence": None, "frames": []}
    refs = [None] * 8
    for unit_index, unit in enumerate(read_units(path)):
        current = None
        for obu_index, item in enumerate(split_obus(unit)):
            kind = item["type"]
            if kind == OBU_SEQUENCE_HEADER:
                sequence = parse_sequence(item["payload"])
                if record["sequence"] is not None and record["sequence"] != sequence:
                    record.setdefault("sequence_changes", []).append({"unit": unit_index, "sequence": sequence})
                record["sequence"] = sequence
            elif kind in (OBU_FRAME_HEADER, OBU_FRAME, OBU_REDUNDANT_FRAME_HEADER):
                if kind == OBU_REDUNDANT_FRAME_HEADER or (kind == OBU_FRAME_HEADER and current is not None):
                    continue
                if record["sequence"] is None:
                    raise HeaderError("a frame header precedes the sequence header")
                reader = BitReader(item["payload"])
                header = {}
                Syntax(header, reader=reader).uncompressed_header(
                    record["sequence"], refs, item["temporal_id"], item["spatial_id"])
                header.update(unit=unit_index, obu=obu_index, temporal_id=item["temporal_id"],
                              spatial_id=item["spatial_id"], tile_groups=0)
                record["frames"].append(header)
                if header.get("inter"):
                    current = None
                    continue
                if header["show_existing_frame"]:
                    if header["frame_type"] == KEY_FRAME:
                        refresh(refs, header)
                    current = None
                else:
                    refresh(refs, header)
                    current = header
                    if kind == OBU_FRAME:
                        current = tile_group(current, item["payload"], (reader.position + 7) // 8)
            elif kind == OBU_TILE_GROUP and current is not None:
                current = tile_group(current, item["payload"], 0)
        record.setdefault("units", 0)
        record["units"] += 1
    return record


# -- composition --------------------------------------------------------------------------------------------------

def frame_parts(path, unit_index):
    """(sequence payload, the frame's OBUs as [(type, payload, temporal_id, spatial_id)]) of one unit of a file."""
    units = read_units(path)
    if unit_index >= len(units):
        raise HeaderError(f"{path} has no unit {unit_index}")
    sequence, frame = None, []
    obus = split_obus(units[unit_index])
    if sum(item["type"] in (OBU_FRAME, OBU_FRAME_HEADER) for item in obus) != 1:
        raise HeaderError(f"{path} unit {unit_index} does not hold exactly one frame header")
    for item in obus:
        if item["type"] == OBU_SEQUENCE_HEADER:
            sequence = item["payload"]
        elif item["type"] in (OBU_FRAME, OBU_FRAME_HEADER, OBU_TILE_GROUP):
            frame.append(item)
    if sequence is None:
        raise HeaderError(f"{path} unit {unit_index} has no sequence header")
    if not frame or frame[0]["type"] not in (OBU_FRAME, OBU_FRAME_HEADER):
        raise HeaderError(f"{path} unit {unit_index} has no frame")
    return sequence, frame


def rewrite_frame(sequence, frame, step, refs):
    """The frame's OBUs with its header rewritten as the step asks."""
    first = frame[0]
    header = {}
    reader = BitReader(first["payload"])
    Syntax(header, reader=reader).uncompressed_header(sequence, refs)
    if header.get("inter") or header["show_existing_frame"]:
        raise HeaderError("a composed frame must be a key or intra-only frame")
    end = reader.position
    lossless, last, pre_skip = header["LosslessArray"], header["LastActiveSegId"], header["SegIdPreSkip"]
    if "hidden" in step:
        if header["frame_type"] != KEY_FRAME:
            raise HeaderError("only a key frame becomes a hidden intra-only frame")
        if not 0 < step["hidden"] < ALL_FRAMES:
            raise HeaderError("an intra-only frame refreshes some slots and not all")
        header.update(frame_type=INTRA_ONLY_FRAME, show_frame=0, showable_frame=1, error_resilient_mode=0,
                      refresh_frame_flags=step["hidden"])
    if "loop_filter_deltas" in step:
        if header["CodedLossless"] or header["allow_intrabc"]:
            raise HeaderError("the frame has no loop filter parameters")
        deltas = step["loop_filter_deltas"]
        ref = list(header.get("loop_filter_ref_deltas", DEFAULT_REF_DELTAS))
        mode = list(header.get("loop_filter_mode_deltas", [0, 0]))
        for i, value in enumerate(deltas.get("ref", [])):
            if value is not None:
                ref[i] = value
        for i, value in enumerate(deltas.get("mode", [])):
            if value is not None:
                mode[i] = value
        # With no primary reference frame every delta starts from its default, so each one off it is coded.
        header["update_ref_delta"] = [int(ref[i] != DEFAULT_REF_DELTAS[i]) for i in range(8)]
        header["update_mode_delta"] = [int(mode[i] != 0) for i in range(2)]
        header.update(loop_filter_delta_enabled=1, loop_filter_delta_update=1, loop_filter_ref_deltas=ref,
                      loop_filter_mode_deltas=mode)
    if "segment_features" in step:
        if not header["segmentation_enabled"]:
            raise HeaderError("segment features need a frame whose segmentation is enabled")
        for segment, features in step["segment_features"].items():
            for feature, value in features.items():
                index = int(segment) * 8 + int(feature)
                header["feature_enabled"][index] = 1
                header["feature_value"][index] = value
    checked = ("frame_type", "show_frame", "showable_frame", "refresh_frame_flags", "loop_filter_ref_deltas",
               "loop_filter_mode_deltas", "feature_enabled", "feature_value")
    intended = json.loads(json.dumps({name: header.get(name) for name in checked}))
    writer = BitWriter()
    Syntax(header, writer=writer).uncompressed_header(sequence, refs)
    if (header["LosslessArray"], header["LastActiveSegId"], header["SegIdPreSkip"]) != (lossless, last, pre_skip):
        raise HeaderError("the change would alter how the tiles parse (lossless segments, LastActiveSegId or "
                          "SegIdPreSkip)")
    check = {}
    Syntax(check, reader=BitReader(writer.bytes())).uncompressed_header(sequence, refs)
    for name in checked:
        if check.get(name) != intended[name]:
            raise HeaderError(f"the header cannot carry the change: {name} reads back as {check.get(name)}, "
                              f"not {intended[name]}")
    if first["type"] == OBU_FRAME:
        tiles = first["payload"][(end + 7) // 8:]
        while writer.position % 8:
            writer.bits(1, 0)
        payload = writer.bytes() + tiles
    else:
        payload = trailing(writer)
    refresh(refs, header)
    rewritten = [(first["type"], payload, first["temporal_id"], first["spatial_id"])]
    rewritten += [(item["type"], item["payload"], item["temporal_id"], item["spatial_id"]) for item in frame[1:]]
    return rewritten, header


def show_existing(sequence, slot, refs):
    header = {"show_existing_frame": 1, "frame_to_show_map_idx": slot}
    if refs[slot] is None or not refs[slot]["showable_frame"]:
        raise HeaderError(f"slot {slot} holds no showable frame")
    if sequence["decoder_model_info_present_flag"] and not sequence.get("equal_picture_interval", 0):
        raise HeaderError("composing show_existing_frame with a decoder model is not supported")
    if sequence["frame_id_numbers_present_flag"]:
        raise HeaderError("composing show_existing_frame with frame ids is not supported")
    writer = BitWriter()
    Syntax(header, writer=writer).uncompressed_header(sequence, refs)
    if header["frame_type"] == KEY_FRAME:
        refresh(refs, header)
    return trailing(writer)


def compose(recipe, base=""):
    """The composed stream's temporal units and its (width, height)."""
    sequence_payload, sequence, refs, units, size = None, None, [None] * 8, [], (0, 0)
    for unit_steps in recipe["units"]:
        out = bytearray(obu(OBU_TEMPORAL_DELIMITER, b""))
        body = bytearray()
        for step in unit_steps:
            if "show_existing" in step:
                if sequence is None:
                    raise HeaderError("show_existing before any frame")
                body += obu(OBU_FRAME_HEADER, show_existing(sequence, step["show_existing"], refs))
                continue
            payload, frame = frame_parts(os.path.join(base, step["frame"]), step.get("unit", 0))
            if sequence_payload is None:
                sequence_payload, sequence = payload, parse_sequence(payload)
                size = (sequence["max_frame_width_minus_1"] + 1, sequence["max_frame_height_minus_1"] + 1)
            elif parse_sequence(payload) != sequence:
                raise HeaderError(f"{step['frame']} has another sequence header")
            rewritten, _ = rewrite_frame(sequence, frame, step, refs)
            for kind, data, temporal_id, spatial_id in rewritten:
                body += obu(kind, data, temporal_id, spatial_id, extension=bool(temporal_id or spatial_id))
        if not units:
            out += obu(OBU_SEQUENCE_HEADER, sequence_payload)
        units.append(bytes(out + body))
    return units, size


# -- AVIF payloads ------------------------------------------------------------------------------------------------

def boxes(data, start=0, end=None):
    end = len(data) if end is None else end
    at = start
    while at + 8 <= end:
        size, kind = struct.unpack_from(">I4s", data, at)
        header = 8
        if size == 1:
            size = struct.unpack_from(">Q", data, at + 8)[0]
            header = 16
        elif size == 0:
            size = end - at
        if size < header or at + size > end:
            raise HeaderError(f"box {kind!r} runs past its parent")
        yield kind.decode("latin-1"), at + header, at + size
        at += size


def child(data, start, end, kind):
    return next(((s, e) for k, s, e in boxes(data, start, end) if k == kind), None)


def uint(data, at, size):
    return int.from_bytes(data[at:at + size], "big") if size else 0


def avif_payloads(data):
    """[(name, payload)]: each av01 item's data and the samples of each track with an av01 sample entry."""
    out = []
    meta = child(data, 0, len(data), "meta")
    if meta:
        start, end = meta[0] + 4, meta[1]
        types = {}
        iinf = child(data, start, end, "iinf")
        if iinf:
            version = data[iinf[0]]
            at = iinf[0] + 4 + (2 if version == 0 else 4)
            for kind, s, e in boxes(data, at, iinf[1]):
                if kind == "infe" and data[s] >= 2:
                    id_size = 2 if data[s] == 2 else 4
                    item = uint(data, s + 4, id_size)
                    types[item] = data[s + 4 + id_size + 2:s + 4 + id_size + 6].decode("latin-1")
        idat = child(data, start, end, "idat")
        iloc = child(data, start, end, "iloc")
        if iloc:
            at = iloc[0]
            version = data[at]
            at += 4
            offset_size, length_size = data[at] >> 4, data[at] & 15
            base_size, index_size = data[at + 1] >> 4, (data[at + 1] & 15) if version in (1, 2) else 0
            at += 2
            count = uint(data, at, 2 if version < 2 else 4)
            at += 2 if version < 2 else 4
            for _ in range(count):
                item = uint(data, at, 2 if version < 2 else 4)
                at += 2 if version < 2 else 4
                method = 0
                if version in (1, 2):
                    method = uint(data, at, 2) & 15
                    at += 2
                at += 2
                base = uint(data, at, base_size)
                at += base_size
                extents = uint(data, at, 2)
                at += 2
                payload = bytearray()
                for _ in range(extents):
                    at += index_size
                    offset = uint(data, at, offset_size)
                    at += offset_size
                    length = uint(data, at, length_size)
                    at += length_size
                    origin = idat[0] if method == 1 and idat else 0
                    payload += data[origin + base + offset:origin + base + offset + length]
                if types.get(item) == "av01":
                    out.append((f"item-{item}.obu", bytes(payload)))
    moov = child(data, 0, len(data), "moov")
    if moov:
        for kind, s, e in boxes(data, *moov):
            if kind != "trak":
                continue
            tkhd = child(data, s, e, "tkhd")
            track = uint(data, tkhd[0] + (20 if data[tkhd[0]] == 1 else 12), 4)
            stbl = child(data, *child(data, *child(data, s, e, "mdia"), "minf"), "stbl")
            stsd = child(data, *stbl, "stsd")
            if stsd is None or data[stsd[0] + 12:stsd[0] + 16] != b"av01":
                continue
            stsz = child(data, *stbl, "stsz")
            fixed, count = uint(data, stsz[0] + 4, 4), uint(data, stsz[0] + 8, 4)
            sizes = [fixed] * count if fixed else [uint(data, stsz[0] + 12 + 4 * i, 4) for i in range(count)]
            stco = child(data, *stbl, "stco")
            wide = stco is None
            stco = stco or child(data, *stbl, "co64")
            chunks = [uint(data, stco[0] + 8 + (8 if wide else 4) * i, 8 if wide else 4)
                      for i in range(uint(data, stco[0] + 4, 4))]
            stsc = child(data, *stbl, "stsc")
            runs = [(uint(data, stsc[0] + 8 + 12 * i, 4), uint(data, stsc[0] + 12 + 12 * i, 4))
                    for i in range(uint(data, stsc[0] + 4, 4))]
            sample = 0
            for chunk_index, chunk_offset in enumerate(chunks, 1):
                per_chunk = next(n for first, n in reversed(runs) if first <= chunk_index)
                at = chunk_offset
                for _ in range(per_chunk):
                    if sample >= count:
                        break
                    out.append((f"track-{track}-{sample}.obu", bytes(data[at:at + sizes[sample]])))
                    at += sizes[sample]
                    sample += 1
    return out


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    read = commands.add_parser("read")
    read.add_argument("file")
    ivf = commands.add_parser("ivf")
    ivf.add_argument("--out", required=True)
    ivf.add_argument("files", nargs="+")
    extract = commands.add_parser("extract")
    extract.add_argument("file")
    extract.add_argument("--out", required=True)
    composer = commands.add_parser("compose")
    composer.add_argument("recipe")
    composer.add_argument("--out", required=True)
    args = parser.parse_args(argv)
    try:
        if args.command == "read":
            print(json.dumps(read_record(args.file), sort_keys=True))
        elif args.command == "ivf":
            units = [unit for path in args.files for unit in read_units(path)]
            sequence = None
            for unit in units:
                for item in split_obus(unit):
                    if item["type"] == OBU_SEQUENCE_HEADER and sequence is None:
                        sequence = parse_sequence(item["payload"])
            if sequence is None:
                raise HeaderError("no sequence header")
            write_ivf(args.out, units, sequence["max_frame_width_minus_1"] + 1,
                      sequence["max_frame_height_minus_1"] + 1)
        elif args.command == "extract":
            with open(args.file, "rb") as f:
                payloads = avif_payloads(f.read())
            os.makedirs(args.out, exist_ok=True)
            for name, payload in payloads:
                with open(os.path.join(args.out, name), "wb") as f:
                    f.write(payload)
            print(json.dumps([name for name, _ in payloads]))
        else:
            with open(args.recipe, encoding="utf-8") as f:
                recipe = json.load(f)
            units, (width, height) = compose(recipe, os.path.dirname(os.path.abspath(args.recipe)))
            write_ivf(args.out, units, width, height)
    except (HeaderError, OSError, KeyError, IndexError, struct.error) as error:
        print(f"av1_headers: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
