// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/encoder_state-bitstream.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// The parameter sets of a still, 7.3.2.1 to 7.3.2.3, its slice header, 7.3.6.1, and the decoder configuration record. The
// sets are not Kvazaar's, whose sets describe a video of level 6.2 and call a 4:0:0 picture Main. The profile is Main Still
// Picture (3, compatible with 1 and 2) for 8-bit 4:2:0, Main 10 (2) for 10-bit 4:2:0, and the format range extensions'
// Monochrome profiles (4, with their constraint flags) for 4:0:0. The file's colr property holds the colour, so the VUI
// says full range and no more.
//
// The slice is Kvazaar's byte for byte but for the zero words that may follow it, so every field its syntax or its decoding
// depends on has Kvazaar's value:
//   SPS  CTB 64, smallest CB 8, TBs of 4 to 32, max_transform_hierarchy_depth_intra 0; sample_adaptive_offset_enabled_flag
//        1; scaling lists, PCM, long-term references and strong_intra_smoothing_enabled_flag 0.
//   PPS  init_qp_minus26 is Qp - 26, not 0, because slice_qp_delta is 0; sign_data_hiding_enabled_flag 1; the loop
//        filter is on with offsets 0 and no slice override. Everything else is 0: dependent segments, output flag, extra
//        header bits, cabac_init_present_flag, transform skip, cu_qp_delta_enabled_flag, chroma QP offsets and their
//        slice flag, transquant bypass, tiles, entropy_coding_sync_enabled_flag,
//        pps_loop_filter_across_slices_enabled_flag, lists modification and the header extension.
// A wrong value here leaves the slice's bytes right and makes every decoder read another picture.
internal static class HevcParameterSets
{
    private const int IntraSlice = 2;

    // profile_tier_level with one sub-layer: general_profile_space to general_level_idc.
    private const int ProfileTierLevelBytes = 12;

    internal static byte[] Vps(HevcEncoderInput input, HevcEncoderSettings settings)
    {
        var bits = new HevcBitWriter();
        bits.WriteBits(0, 4); // vps_video_parameter_set_id
        bits.WriteBits(3, 2); // vps_base_layer_internal_flag, vps_base_layer_available_flag
        bits.WriteBits(0, 6); // vps_max_layers_minus1
        bits.WriteBits(0, 3); // vps_max_sub_layers_minus1
        bits.WriteBits(1, 1); // vps_temporal_id_nesting_flag
        bits.WriteBits(0xffff, 16); // vps_reserved_0xffff_16bits
        WriteProfileTierLevel(bits, input, settings);
        WriteSubLayerOrderingInfo(bits);
        bits.WriteBits(0, 6); // vps_max_layer_id
        bits.WriteUnsignedExpGolomb(0); // vps_num_layer_sets_minus1
        bits.WriteBits(0, 1); // vps_timing_info_present_flag
        bits.WriteBits(0, 1); // vps_extension_flag
        bits.WriteTrailingBits();
        return bits.ToNalUnit(HevcNalTypes.Vps);
    }

    // The conformance window crops the rounding to eight samples, in units of two samples at 4:2:0 and of one at 4:0:0.
    // The VUI holds the range alone, because without it a decoder takes limited range, which would widen alpha.
    internal static byte[] Sps(HevcEncoderInput input, HevcEncoderSettings settings)
    {
        bool hasChroma = input.Cb is not null;
        int width = CodedSide(input.Width);
        int height = CodedSide(input.Height);
        var bits = new HevcBitWriter();
        bits.WriteBits(0, 4); // sps_video_parameter_set_id
        bits.WriteBits(0, 3); // sps_max_sub_layers_minus1
        bits.WriteBits(1, 1); // sps_temporal_id_nesting_flag
        WriteProfileTierLevel(bits, input, settings);
        bits.WriteUnsignedExpGolomb(0); // sps_seq_parameter_set_id
        bits.WriteUnsignedExpGolomb(hasChroma ? 1u : 0u); // chroma_format_idc
        bits.WriteUnsignedExpGolomb((uint)width); // pic_width_in_luma_samples
        bits.WriteUnsignedExpGolomb((uint)height); // pic_height_in_luma_samples
        if (width != input.Width || height != input.Height)
        {
            int unit = hasChroma ? 2 : 1;
            bits.WriteBits(1, 1); // conformance_window_flag
            bits.WriteUnsignedExpGolomb(0); // conf_win_left_offset
            bits.WriteUnsignedExpGolomb((uint)((width - input.Width) / unit)); // conf_win_right_offset
            bits.WriteUnsignedExpGolomb(0); // conf_win_top_offset
            bits.WriteUnsignedExpGolomb((uint)((height - input.Height) / unit)); // conf_win_bottom_offset
        }
        else
        {
            bits.WriteBits(0, 1); // conformance_window_flag
        }

        bits.WriteUnsignedExpGolomb((uint)settings.BitDepth - 8); // bit_depth_luma_minus8
        bits.WriteUnsignedExpGolomb((uint)settings.BitDepth - 8); // bit_depth_chroma_minus8
        bits.WriteUnsignedExpGolomb(0); // log2_max_pic_order_cnt_lsb_minus4
        WriteSubLayerOrderingInfo(bits);
        bits.WriteUnsignedExpGolomb(0); // log2_min_luma_coding_block_size_minus3
        bits.WriteUnsignedExpGolomb(3); // log2_diff_max_min_luma_coding_block_size
        bits.WriteUnsignedExpGolomb(0); // log2_min_luma_transform_block_size_minus2
        bits.WriteUnsignedExpGolomb(3); // log2_diff_max_min_luma_transform_block_size
        bits.WriteUnsignedExpGolomb(0); // max_transform_hierarchy_depth_inter
        bits.WriteUnsignedExpGolomb(0); // max_transform_hierarchy_depth_intra
        bits.WriteBits(0, 1); // scaling_list_enabled_flag
        bits.WriteBits(0, 1); // amp_enabled_flag
        bits.WriteBits(1, 1); // sample_adaptive_offset_enabled_flag
        bits.WriteBits(0, 1); // pcm_enabled_flag
        bits.WriteUnsignedExpGolomb(0); // num_short_term_ref_pic_sets
        bits.WriteBits(0, 1); // long_term_ref_pics_present_flag
        bits.WriteBits(0, 1); // sps_temporal_mvp_enabled_flag
        bits.WriteBits(0, 1); // strong_intra_smoothing_enabled_flag
        bits.WriteBits(1, 1); // vui_parameters_present_flag
        bits.WriteBits(0, 2); // aspect_ratio_info_present_flag, overscan_info_present_flag
        bits.WriteBits(1, 1); // video_signal_type_present_flag
        bits.WriteBits(5, 3); // video_format: unspecified
        bits.WriteBits(1, 1); // video_full_range_flag
        bits.WriteBits(0, 1); // colour_description_present_flag
        bits.WriteBits(0, 5); // chroma_loc_info, neutral_chroma, field_seq, frame_field_info, default_display_window
        bits.WriteBits(0, 2); // vui_timing_info_present_flag, bitstream_restriction_flag
        bits.WriteBits(0, 1); // sps_extension_present_flag
        bits.WriteTrailingBits();
        return bits.ToNalUnit(HevcNalTypes.Sps);
    }

    internal static byte[] Pps(HevcEncoderSettings settings)
    {
        var bits = new HevcBitWriter();
        bits.WriteUnsignedExpGolomb(0); // pps_pic_parameter_set_id
        bits.WriteUnsignedExpGolomb(0); // pps_seq_parameter_set_id
        bits.WriteBits(0, 1); // dependent_slice_segments_enabled_flag
        bits.WriteBits(0, 1); // output_flag_present_flag
        bits.WriteBits(0, 3); // num_extra_slice_header_bits
        bits.WriteBits(1, 1); // sign_data_hiding_enabled_flag
        bits.WriteBits(0, 1); // cabac_init_present_flag
        bits.WriteUnsignedExpGolomb(0); // num_ref_idx_l0_default_active_minus1
        bits.WriteUnsignedExpGolomb(0); // num_ref_idx_l1_default_active_minus1
        bits.WriteSignedExpGolomb(settings.Qp - 26); // init_qp_minus26
        bits.WriteBits(0, 1); // constrained_intra_pred_flag
        bits.WriteBits(0, 1); // transform_skip_enabled_flag
        bits.WriteBits(0, 1); // cu_qp_delta_enabled_flag
        bits.WriteSignedExpGolomb(0); // pps_cb_qp_offset
        bits.WriteSignedExpGolomb(0); // pps_cr_qp_offset
        bits.WriteBits(0, 1); // pps_slice_chroma_qp_offsets_present_flag
        bits.WriteBits(0, 1); // weighted_pred_flag
        bits.WriteBits(0, 1); // weighted_bipred_flag
        bits.WriteBits(0, 1); // transquant_bypass_enabled_flag
        bits.WriteBits(0, 1); // tiles_enabled_flag
        bits.WriteBits(0, 1); // entropy_coding_sync_enabled_flag
        bits.WriteBits(0, 1); // pps_loop_filter_across_slices_enabled_flag
        bits.WriteBits(0, 1); // deblocking_filter_control_present_flag
        bits.WriteBits(0, 1); // pps_scaling_list_data_present_flag
        bits.WriteBits(0, 1); // lists_modification_present_flag
        bits.WriteUnsignedExpGolomb(0); // log2_parallel_merge_level_minus2
        bits.WriteBits(0, 1); // slice_segment_header_extension_present_flag
        bits.WriteBits(0, 1); // pps_extension_present_flag
        bits.WriteTrailingBits();
        return bits.ToNalUnit(HevcNalTypes.Pps);
    }

    // slice_segment_header of the picture's one slice, an IDR_W_RADL (NAL unit type 19), with its byte_alignment, after
    // which the arithmetic coder starts. output also learns the bins 7.4.3.10 allows for the picture's size: the bits of its
    // raw samples over 32, a 4:0:0 picture's counted twice as in HM.
    internal static void WriteSliceHeader(HevcBitWriter output, HevcEncoderInput input, HevcEncoderSettings settings)
    {
        output.WriteBits(1, 1); // first_slice_segment_in_pic_flag
        output.WriteBits(0, 1); // no_output_of_prior_pics_flag
        output.WriteUnsignedExpGolomb(0); // slice_pic_parameter_set_id
        output.WriteUnsignedExpGolomb(IntraSlice); // slice_type
        output.WriteBits(1, 1); // slice_sao_luma_flag
        if (input.Cb is not null)
            output.WriteBits(1, 1); // slice_sao_chroma_flag
        output.WriteSignedExpGolomb(0); // slice_qp_delta
        output.WriteTrailingBits();

        long samples = (long)CodedSide(input.Width) * CodedSide(input.Height);
        output.BinsForSize = (input.Cb is null ? samples * 2 : samples * 3 / 2) * settings.BitDepth / 32;
    }

    // HEVCDecoderConfigurationRecord of ISO/IEC 14496-15 8.3.3.1 with four-byte lengths and one array per set.
    internal static byte[] Configuration(HevcEncodedPicture picture)
    {
        ArgumentNullException.ThrowIfNull(picture);
        HevcNalUnit unit = HevcNalUnit.Parse(picture.Sps);
        var sps = HevcSps.Read(unit, null);
        ReadOnlySpan<byte[]> sets = [picture.Vps, picture.Sps, picture.Pps];
        int length = 23;
        foreach (byte[] set in sets)
            length += 5 + set.Length;

        byte[] record = new byte[length];
        record[0] = 1; // configurationVersion
        unit.Rbsp.Slice(1, ProfileTierLevelBytes).CopyTo(record.AsSpan(1));
        record[13] = 0xf0; // min_spatial_segmentation_idc 0
        record[15] = 0xfc; // parallelismType 0
        record[16] = (byte)(0xfc | sps.ChromaFormatIdc);
        record[17] = (byte)(0xf8 | (sps.BitDepthLuma - 8));
        record[18] = (byte)(0xf8 | (sps.BitDepthChroma - 8));
        record[21] = 0x0f; // one nested temporal layer, lengthSizeMinusOne 3
        record[22] = (byte)sets.Length;
        Span<byte> free = record.AsSpan(23);
        foreach (byte[] set in sets)
        {
            free[0] = (byte)(0x80 | (set[0] >> 1)); // array_completeness, NAL_unit_type
            BinaryPrimitives.WriteUInt16BigEndian(free[1..], 1);
            BinaryPrimitives.WriteUInt16BigEndian(free[3..], checked((ushort)set.Length));
            set.CopyTo(free[5..]);
            free = free[(5 + set.Length)..];
        }

        return record;
    }

    private static int CodedSide(int side) => (side + 7) & ~7;

    private static void WriteProfileTierLevel(HevcBitWriter bits, HevcEncoderInput input, HevcEncoderSettings settings)
    {
        (uint profile, uint compatibility) = (input.Cb is not null, settings.BitDepth) switch
        {
            (false, _) => (4u, Compatible(4)),
            (true, 8) => (3u, Compatible(1) | Compatible(2) | Compatible(3)),
            _ => (2u, Compatible(2)),
        };
        bits.WriteBits(0, 2); // general_profile_space
        bits.WriteBits(0, 1); // general_tier_flag
        bits.WriteBits(profile, 5); // general_profile_idc
        bits.WriteBits(compatibility, 32); // general_profile_compatibility_flag
        bits.WriteBits(1, 1); // general_progressive_source_flag
        bits.WriteBits(0, 1); // general_interlaced_source_flag
        bits.WriteBits(1, 1); // general_non_packed_constraint_flag
        bits.WriteBits(1, 1); // general_frame_only_constraint_flag

        // Table A.2's Monochrome and Monochrome 10 rows: the depth, 4:2:2, 4:2:0 and monochrome limits, then intra and one
        // picture only 0 and lower bit rate 1. Reserved zeros in the other profiles.
        uint monochrome = settings.BitDepth == 8 ? 0b111_111_001u : 0b110_111_001u;
        bits.WriteBits(profile == 4 ? monochrome : 0, 9);
        bits.WriteBits(0, 32);
        bits.WriteBits(0, 3);
        bits.WriteBits((uint)HevcLevels.For(CodedSide(input.Width), CodedSide(input.Height)), 8); // general_level_idc

        static uint Compatible(int profile) => 1u << (31 - profile);
    }

    // The ordering information of the one sub-layer: a picture buffer of one, no reordering, no latency limit.
    private static void WriteSubLayerOrderingInfo(HevcBitWriter bits)
    {
        bits.WriteBits(1, 1); // sub_layer_ordering_info_present_flag
        bits.WriteUnsignedExpGolomb(0); // max_dec_pic_buffering_minus1
        bits.WriteUnsignedExpGolomb(0); // max_num_reorder_pics
        bits.WriteUnsignedExpGolomb(0); // max_latency_increase_plus1
    }
}
