namespace Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

// video_parameter_set_rbsp(), 7.3.2.1. A single-layer still picture uses nothing from it; it is parsed so a malformed
// one is refused like any other header.
internal sealed class HevcVps
{
    private HevcVps(int id) => Id = id;

    internal int Id { get; }

    internal static HevcVps Read(HevcNalUnit unit, HevcSyntaxTrace? trace)
    {
        var reader = new HevcBitReader(unit.Rbsp, trace);
        int id = (int)reader.U(4, "vps_video_parameter_set_id");
        reader.Flag("vps_base_layer_internal_flag");
        reader.Flag("vps_base_layer_available_flag");
        reader.U(6, "vps_max_layers_minus1");
        int maxSubLayersMinus1 = (int)reader.U(3, "vps_max_sub_layers_minus1");
        if (maxSubLayersMinus1 > 6)
            throw new MalformedFileException("An HEVC VPS's vps_max_sub_layers_minus1 is above 6.");
        reader.Flag("vps_temporal_id_nesting_flag");
        reader.U(16, "vps_reserved_0xffff_16bits");
        HevcProfileTierLevel.Read(ref reader, true, maxSubLayersMinus1);
        bool orderingInfo = reader.Flag("vps_sub_layer_ordering_info_present_flag");
        for (int i = orderingInfo ? 0 : maxSubLayersMinus1; i <= maxSubLayersMinus1; i++)
        {
            reader.Ue("vps_max_dec_pic_buffering_minus1[i]");
            reader.Ue("vps_max_num_reorder_pics[i]");
            reader.Ue("vps_max_latency_increase_plus1[i]");
        }

        int maxLayerId = (int)reader.U(6, "vps_max_layer_id");
        uint layerSetsMinus1 = reader.Ue("vps_num_layer_sets_minus1");
        if (layerSetsMinus1 > 1023)
            throw new MalformedFileException("An HEVC VPS's vps_num_layer_sets_minus1 is above 1023.");
        for (uint i = 1; i <= layerSetsMinus1; i++)
        {
            for (int j = 0; j <= maxLayerId; j++)
                reader.Flag("layer_id_included_flag[opsIdx][i]");
        }

        if (reader.Flag("vps_timing_info_present_flag"))
        {
            reader.U(32, "vps_num_units_in_tick");
            reader.U(32, "vps_time_scale");
            if (reader.Flag("vps_poc_proportional_to_timing_flag"))
                reader.Ue("vps_num_ticks_poc_diff_one_minus1");
            uint hrdCount = reader.Ue("vps_num_hrd_parameters");
            if (hrdCount > layerSetsMinus1 + 1)
                throw new MalformedFileException("An HEVC VPS has more HRD parameter sets than layer sets.");
            for (uint i = 0; i < hrdCount; i++)
            {
                reader.Ue("hrd_layer_set_idx[i]");
                bool common = i == 0 || reader.Flag("cprms_present_flag[i]");
                HevcVui.SkipHrdParameters(ref reader, common, maxSubLayersMinus1);
            }
        }

        // vps_extension_data_flag bits, if any, are ignored (7.4.3.1).
        if (!reader.Flag("vps_extension_flag"))
            reader.RbspTrailingBits("VPS");
        return new HevcVps(id);
    }
}
