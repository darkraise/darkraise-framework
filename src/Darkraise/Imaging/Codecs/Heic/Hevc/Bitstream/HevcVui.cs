namespace Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

// vui_parameters(), E.2.1: the colour description is kept (D5); the rest is read to reach the SPS's later syntax.
internal sealed class HevcVui
{
    private const int MaxCpbCount = 32;

    internal bool VideoFullRange { get; private init; }

    internal bool ColourDescriptionPresent { get; private init; }

    internal int ColourPrimaries { get; private init; }

    internal int TransferCharacteristics { get; private init; }

    internal int MatrixCoefficients { get; private init; }

    internal static HevcVui Read(ref HevcBitReader reader, int maxSubLayersMinus1)
    {
        if (reader.Flag("aspect_ratio_info_present_flag") && reader.U(8, "aspect_ratio_idc") == 255)
        {
            reader.U(16, "sar_width");
            reader.U(16, "sar_height");
        }

        if (reader.Flag("overscan_info_present_flag"))
            reader.Flag("overscan_appropriate_flag");

        bool fullRange = false;
        bool described = false;
        int primaries = 2;
        int transfer = 2;
        int matrix = 2;
        if (reader.Flag("video_signal_type_present_flag"))
        {
            reader.U(3, "video_format");
            fullRange = reader.Flag("video_full_range_flag");
            described = reader.Flag("colour_description_present_flag");
            if (described)
            {
                primaries = (int)reader.U(8, "colour_primaries");
                transfer = (int)reader.U(8, "transfer_characteristics");
                matrix = (int)reader.U(8, "matrix_coeffs");
            }
        }

        if (reader.Flag("chroma_loc_info_present_flag"))
        {
            reader.Ue("chroma_sample_loc_type_top_field");
            reader.Ue("chroma_sample_loc_type_bottom_field");
        }

        reader.Flag("neutral_chroma_indication_flag");
        reader.Flag("field_seq_flag");
        reader.Flag("frame_field_info_present_flag");
        if (reader.Flag("default_display_window_flag"))
        {
            reader.Ue("def_disp_win_left_offset");
            reader.Ue("def_disp_win_right_offset");
            reader.Ue("def_disp_win_top_offset");
            reader.Ue("def_disp_win_bottom_offset");
        }

        if (reader.Flag("vui_timing_info_present_flag"))
        {
            reader.U(32, "vui_num_units_in_tick");
            reader.U(32, "vui_time_scale");
            if (reader.Flag("vui_poc_proportional_to_timing_flag"))
                reader.Ue("vui_num_ticks_poc_diff_one_minus1");
            if (reader.Flag("vui_hrd_parameters_present_flag"))
                SkipHrdParameters(ref reader, true, maxSubLayersMinus1);
        }

        if (reader.Flag("bitstream_restriction_flag"))
        {
            reader.Flag("tiles_fixed_structure_flag");
            reader.Flag("motion_vectors_over_pic_boundaries_flag");
            reader.Flag("restricted_ref_pic_lists_flag");
            reader.Ue("min_spatial_segmentation_idc");
            reader.Ue("max_bytes_per_pic_denom");
            reader.Ue("max_bits_per_min_cu_denom");
            reader.Ue("log2_max_mv_length_horizontal");
            reader.Ue("log2_max_mv_length_vertical");
        }

        return new HevcVui
        {
            VideoFullRange = fullRange,
            ColourDescriptionPresent = described,
            ColourPrimaries = primaries,
            TransferCharacteristics = transfer,
            MatrixCoefficients = matrix,
        };
    }

    // hrd_parameters(), E.2.2, and sub_layer_hrd_parameters(), E.2.3.
    internal static void SkipHrdParameters(ref HevcBitReader reader, bool commonInfPresent, int maxSubLayersMinus1)
    {
        bool nal = false;
        bool vcl = false;
        bool subPic = false;
        if (commonInfPresent)
        {
            nal = reader.Flag("nal_hrd_parameters_present_flag");
            vcl = reader.Flag("vcl_hrd_parameters_present_flag");
            if (nal || vcl)
            {
                subPic = reader.Flag("sub_pic_hrd_params_present_flag");
                if (subPic)
                {
                    reader.U(8, "tick_divisor_minus2");
                    reader.U(5, "du_cpb_removal_delay_increment_length_minus1");
                    reader.Flag("sub_pic_cpb_params_in_pic_timing_sei_flag");
                    reader.U(5, "dpb_output_delay_du_length_minus1");
                }

                reader.U(4, "bit_rate_scale");
                reader.U(4, "cpb_size_scale");
                if (subPic)
                    reader.U(4, "cpb_size_du_scale");
                reader.U(5, "initial_cpb_removal_delay_length_minus1");
                reader.U(5, "au_cpb_removal_delay_length_minus1");
                reader.U(5, "dpb_output_delay_length_minus1");
            }
        }

        for (int i = 0; i <= maxSubLayersMinus1; i++)
        {
            bool withinCvs = reader.Flag("fixed_pic_rate_general_flag") || reader.Flag("fixed_pic_rate_within_cvs_flag");
            bool lowDelay = false;
            if (withinCvs)
                reader.Ue("elemental_duration_in_tc_minus1");
            else
                lowDelay = reader.Flag("low_delay_hrd_flag");
            uint cpbCount = 1;
            if (!lowDelay)
            {
                cpbCount = reader.Ue("cpb_cnt_minus1") + 1;
                if (cpbCount > MaxCpbCount)
                    throw new MalformedFileException("An HEVC HRD's cpb_cnt_minus1 is above 31.");
            }

            for (int layer = (nal ? 1 : 0) + (vcl ? 1 : 0); layer > 0; layer--)
            {
                for (uint k = 0; k < cpbCount; k++)
                {
                    reader.Ue("bit_rate_value_minus1");
                    reader.Ue("cpb_size_value_minus1");
                    if (subPic)
                    {
                        reader.Ue("cpb_size_du_value_minus1");
                        reader.Ue("bit_rate_du_value_minus1");
                    }

                    reader.Flag("cbr_flag");
                }
            }
        }
    }
}
