namespace Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

// seq_parameter_set_rbsp(), 7.3.2.2, with the ranges of 7.4.3.2 checked where they are parsed (D11) and the formats
// outside Main and Main 10, 4:0:0 aside, refused (D2).
internal sealed class HevcSps
{
    // A.4.1: pic_width_in_luma_samples and pic_height_in_luma_samples are at most Sqrt(MaxLumaPs * 8) at level 6.2.
    internal const int MaxPictureSide = 16888;

    private const int MaxShortTermSets = 64;
    private const int MaxLongTermSps = 32;

    private HevcSps() { }

    internal int Id { get; private init; }

    internal int VpsId { get; private init; }

    internal int MaxSubLayersMinus1 { get; private init; }

    internal HevcProfileTierLevel ProfileTierLevel { get; private init; } = null!;

    // Decoders of version 1 ignore what the extension flags bring. Some streams of its profiles have other bits there, and the
    // base layer of a video with several layers shares its PPS with them. Images are refused.
    internal bool IgnoresExtensions { get; private init; }

    // 0 for 4:0:0, 1 for 4:2:0: the only two decoded (D2).
    internal int ChromaFormatIdc { get; private init; }

    internal int Width { get; private init; }

    internal int Height { get; private init; }

    // The conformance window in luma samples.
    internal int CropLeft { get; private init; }

    internal int CropRight { get; private init; }

    internal int CropTop { get; private init; }

    internal int CropBottom { get; private init; }

    internal int BitDepthLuma { get; private init; }

    internal int BitDepthChroma { get; private init; }

    internal int Log2MaxPicOrderCntLsb { get; private init; }

    // sps_max_dec_pic_buffering_minus1 of the highest sub-layer.
    internal int MaxDecPicBufferingMinus1 { get; private init; }

    // sps_max_num_reorder_pics and sps_max_latency_increase_plus1 of the highest sub-layer.
    internal int MaxNumReorderPics { get; private init; }

    internal uint MaxLatencyIncreasePlus1 { get; private init; }

    internal int Log2MinCbSize { get; private init; }

    internal int Log2CtbSize { get; private init; }

    internal int Log2MinTbSize { get; private init; }

    internal int Log2MaxTbSize { get; private init; }

    internal int MaxTransformHierarchyDepthInter { get; private init; }

    internal int MaxTransformHierarchyDepthIntra { get; private init; }

    internal bool ScalingListEnabled { get; private init; }

    // The SPS's lists when scaling lists are on: coded, or every list default when no data is sent.
    internal HevcScalingList? ScalingList { get; private init; }

    internal bool AmpEnabled { get; private init; }

    internal bool SaoEnabled { get; private init; }

    internal bool PcmEnabled { get; private init; }

    internal int PcmBitDepthLuma { get; private init; }

    internal int PcmBitDepthChroma { get; private init; }

    internal int Log2MinPcmCbSize { get; private init; }

    internal int Log2MaxPcmCbSize { get; private init; }

    internal bool PcmLoopFilterDisabled { get; private init; }

    internal HevcShortTermRps[] ShortTermSets { get; private init; } = [];

    internal bool LongTermRefPicsPresent { get; private init; }

    internal int NumLongTermRefPicsSps => LongTermPictures.Length;

    // lt_ref_pic_poc_lsb_sps and used_by_curr_pic_lt_sps_flag.
    internal (int OrderLsb, bool IsUsed)[] LongTermPictures { get; private init; } = [];

    internal bool TemporalMvpEnabled { get; private init; }

    internal bool StrongIntraSmoothingEnabled { get; private init; }

    internal HevcVui? Vui { get; private init; }

    internal int SubWidthC => ChromaFormatIdc == 1 ? 2 : 1;

    internal int SubHeightC => ChromaFormatIdc == 1 ? 2 : 1;

    internal int CtbSize => 1 << Log2CtbSize;

    internal int PicWidthInCtbs => (Width + CtbSize - 1) >> Log2CtbSize;

    internal int PicHeightInCtbs => (Height + CtbSize - 1) >> Log2CtbSize;

    internal int PicSizeInCtbs => PicWidthInCtbs * PicHeightInCtbs;

    internal int QpBdOffsetLuma => 6 * (BitDepthLuma - 8);

    internal int QpBdOffsetChroma => 6 * (BitDepthChroma - 8);

    internal static HevcSps Read(HevcNalUnit unit, HevcSyntaxTrace? trace, bool isVideo = false)
    {
        var reader = new HevcBitReader(unit.Rbsp, trace);
        int vpsId = (int)reader.U(4, "sps_video_parameter_set_id");
        int maxSubLayersMinus1 = (int)reader.U(3, "sps_max_sub_layers_minus1");
        if (maxSubLayersMinus1 > 6)
            throw Malformed("sps_max_sub_layers_minus1 is above 6");
        reader.Flag("sps_temporal_id_nesting_flag");
        HevcProfileTierLevel ptl = HevcProfileTierLevel.Read(ref reader, true, maxSubLayersMinus1);
        uint id = reader.Ue("sps_seq_parameter_set_id");
        if (id > 15)
            throw Malformed("sps_seq_parameter_set_id is above 15");

        uint chromaFormatIdc = reader.Ue("chroma_format_idc");
        if (chromaFormatIdc > 3)
            throw Malformed("chroma_format_idc is above 3");
        if (chromaFormatIdc > 1)
            throw new UnsupportedFormatException("HEVC 4:2:2 and 4:4:4 are not decoded: only 4:2:0 and 4:0:0 are.");
        int sub = chromaFormatIdc == 1 ? 2 : 1;

        uint width = reader.Ue("pic_width_in_luma_samples");
        uint height = reader.Ue("pic_height_in_luma_samples");
        if (width == 0 || height == 0 || width > MaxPictureSide || height > MaxPictureSide)
            throw Malformed($"picture size {width}x{height} is outside 1 to {MaxPictureSide} on each side");

        uint left = 0;
        uint right = 0;
        uint top = 0;
        uint bottom = 0;
        if (reader.Flag("conformance_window_flag"))
        {
            left = reader.Ue("conf_win_left_offset");
            right = reader.Ue("conf_win_right_offset");
            top = reader.Ue("conf_win_top_offset");
            bottom = reader.Ue("conf_win_bottom_offset");
            if (((long)left + right) * sub >= width || ((long)top + bottom) * sub >= height)
                throw Malformed("conformance window leaves no picture");
        }

        int bitDepthLuma = BitDepth(ref reader, "bit_depth_luma_minus8");
        int bitDepthChroma = BitDepth(ref reader, "bit_depth_chroma_minus8");

        uint pocLsbMinus4 = reader.Ue("log2_max_pic_order_cnt_lsb_minus4");
        if (pocLsbMinus4 > 12)
            throw Malformed("log2_max_pic_order_cnt_lsb_minus4 is above 12");

        int maxDecPicBufferingMinus1 = 0;
        uint reordered = 0;
        uint latency = 0;
        bool orderingInfo = reader.Flag("sps_sub_layer_ordering_info_present_flag");
        for (int i = orderingInfo ? 0 : maxSubLayersMinus1; i <= maxSubLayersMinus1; i++)
        {
            uint buffering = reader.Ue("sps_max_dec_pic_buffering_minus1[i]");
            if (buffering > 15)
                throw Malformed("sps_max_dec_pic_buffering_minus1 is above 15");
            reordered = reader.Ue("sps_max_num_reorder_pics[i]");
            if (reordered > buffering)
                throw Malformed("sps_max_num_reorder_pics is above sps_max_dec_pic_buffering_minus1");
            latency = reader.Ue("sps_max_latency_increase_plus1[i]");
            maxDecPicBufferingMinus1 = (int)buffering;
        }

        // The coding block, CTB and transform sizes: CTBs of 16 to 64, transforms of 4 to 32 below the minimum CB.
        uint minCbMinus3 = reader.Ue("log2_min_luma_coding_block_size_minus3");
        uint ctbDiff = reader.Ue("log2_diff_max_min_luma_coding_block_size");
        if (minCbMinus3 > 3 || ctbDiff > 3 || minCbMinus3 + 3 + ctbDiff is < 4 or > 6)
            throw Malformed("CTB size is outside 16 to 64, or the minimum coding block is above it");
        int log2MinCb = (int)minCbMinus3 + 3;
        int log2Ctb = log2MinCb + (int)ctbDiff;
        if (width % (1u << log2MinCb) != 0 || height % (1u << log2MinCb) != 0)
            throw Malformed("picture size is not a multiple of the minimum coding block");

        uint minTbMinus2 = reader.Ue("log2_min_luma_transform_block_size_minus2");
        uint tbDiff = reader.Ue("log2_diff_max_min_luma_transform_block_size");
        if (
            minTbMinus2 > 3
            || minTbMinus2 + 2 >= (uint)log2MinCb
            || tbDiff > 3
            || minTbMinus2 + 2 + tbDiff > (uint)Math.Min(log2Ctb, 5)
        )
            throw Malformed("transform block sizes are outside 4 to 32, below the minimum coding block and the CTB");
        int log2MinTb = (int)minTbMinus2 + 2;
        int log2MaxTb = log2MinTb + (int)tbDiff;

        uint depthInter = reader.Ue("max_transform_hierarchy_depth_inter");
        uint depthIntra = reader.Ue("max_transform_hierarchy_depth_intra");
        if (depthInter > (uint)(log2Ctb - log2MinTb) || depthIntra > (uint)(log2Ctb - log2MinTb))
            throw Malformed("a transform hierarchy depth is above the CTB size over the minimum transform");

        bool scalingEnabled = reader.Flag("scaling_list_enabled_flag");
        HevcScalingList? scalingList = null;
        if (scalingEnabled)
        {
            scalingList = reader.Flag("sps_scaling_list_data_present_flag")
                ? HevcScalingList.Read(ref reader)
                : HevcScalingList.Default();
        }

        bool amp = reader.Flag("amp_enabled_flag");
        bool sao = reader.Flag("sample_adaptive_offset_enabled_flag");
        bool pcm = reader.Flag("pcm_enabled_flag");
        int pcmDepthLuma = 0;
        int pcmDepthChroma = 0;
        int log2MinPcm = 0;
        int log2MaxPcm = 0;
        bool pcmLoopFilterDisabled = false;
        if (pcm)
        {
            pcmDepthLuma = (int)reader.U(4, "pcm_sample_bit_depth_luma_minus1") + 1;
            pcmDepthChroma = (int)reader.U(4, "pcm_sample_bit_depth_chroma_minus1") + 1;
            if (pcmDepthLuma > bitDepthLuma || pcmDepthChroma > bitDepthChroma)
                throw Malformed("a PCM sample depth is above the picture's");
            uint minPcmMinus3 = reader.Ue("log2_min_pcm_luma_coding_block_size_minus3");
            uint pcmDiff = reader.Ue("log2_diff_max_min_pcm_luma_coding_block_size");
            int limit = Math.Min(log2Ctb, 5);
            if (
                minPcmMinus3 > 2
                || minPcmMinus3 + 3 < (uint)Math.Min(log2MinCb, 5)
                || minPcmMinus3 + 3 > (uint)limit
                || pcmDiff > 2
                || minPcmMinus3 + 3 + pcmDiff > (uint)limit
            )
                throw Malformed("PCM coding block sizes are outside the minimum coding block to Min(CTB, 32)");
            log2MinPcm = (int)minPcmMinus3 + 3;
            log2MaxPcm = log2MinPcm + (int)pcmDiff;
            pcmLoopFilterDisabled = reader.Flag("pcm_loop_filter_disable_flag");
        }

        uint setCount = reader.Ue("num_short_term_ref_pic_sets");
        if (setCount > MaxShortTermSets)
            throw Malformed("num_short_term_ref_pic_sets is above 64");
        var sets = new HevcShortTermRps[setCount];
        for (int i = 0; i < sets.Length; i++)
            sets[i] = HevcShortTermRps.Read(ref reader, i, sets.Length, sets.AsSpan(0, i), maxDecPicBufferingMinus1);

        bool longTerm = reader.Flag("long_term_ref_pics_present_flag");
        (int, bool)[] longTermPictures = [];
        if (longTerm)
        {
            uint count = reader.Ue("num_long_term_ref_pics_sps");
            if (count > MaxLongTermSps)
                throw Malformed("num_long_term_ref_pics_sps is above 32");
            longTermPictures = new (int, bool)[count];
            foreach (ref (int, bool) picture in longTermPictures.AsSpan())
            {
                int lsb = (int)reader.U((int)pocLsbMinus4 + 4, "lt_ref_pic_poc_lsb_sps");
                picture = (lsb, reader.Flag("used_by_curr_pic_lt_sps_flag[i]"));
            }
        }

        bool temporalMvp = reader.Flag("sps_temporal_mvp_enabled_flag");
        bool strongSmoothing = reader.Flag("strong_intra_smoothing_enable_flag");
        HevcVui? vui = reader.Flag("vui_parameters_present_flag") ? HevcVui.Read(ref reader, maxSubLayersMinus1) : null;

        bool ignoresExtensions = isVideo && ptl.IsOfVersion1;
        bool extensionData = false;
        if (reader.Flag("sps_extension_present_flag"))
        {
            bool range = reader.Flag("sps_range_extension_flag");
            bool multilayer = reader.Flag("sps_multilayer_extension_flag");
            bool threeD = reader.Flag("sps_3d_extension_flag");
            bool scc = reader.Flag("sps_scc_extension_flag");
            bool isExtended = range || multilayer || threeD || scc;
            if (isExtended && !ignoresExtensions)
                throw new UnsupportedFormatException("HEVC range, multilayer, 3D and screen content extensions are not decoded.");
            extensionData = reader.U(4, "sps_extension_4bits") != 0 || isExtended;
        }

        // sps_extension_data_flag bits, if any, are ignored (7.4.3.2.1).
        if (!extensionData)
            reader.RbspTrailingBits("SPS");

        return new HevcSps
        {
            Id = (int)id,
            VpsId = vpsId,
            MaxSubLayersMinus1 = maxSubLayersMinus1,
            ProfileTierLevel = ptl,
            IgnoresExtensions = ignoresExtensions,
            ChromaFormatIdc = (int)chromaFormatIdc,
            Width = (int)width,
            Height = (int)height,
            CropLeft = (int)left * sub,
            CropRight = (int)right * sub,
            CropTop = (int)top * sub,
            CropBottom = (int)bottom * sub,
            BitDepthLuma = bitDepthLuma,
            BitDepthChroma = bitDepthChroma,
            Log2MaxPicOrderCntLsb = (int)pocLsbMinus4 + 4,
            MaxDecPicBufferingMinus1 = maxDecPicBufferingMinus1,
            MaxNumReorderPics = (int)reordered,
            MaxLatencyIncreasePlus1 = latency,
            Log2MinCbSize = log2MinCb,
            Log2CtbSize = log2Ctb,
            Log2MinTbSize = log2MinTb,
            Log2MaxTbSize = log2MaxTb,
            MaxTransformHierarchyDepthInter = (int)depthInter,
            MaxTransformHierarchyDepthIntra = (int)depthIntra,
            ScalingListEnabled = scalingEnabled,
            ScalingList = scalingList,
            AmpEnabled = amp,
            SaoEnabled = sao,
            PcmEnabled = pcm,
            PcmBitDepthLuma = pcmDepthLuma,
            PcmBitDepthChroma = pcmDepthChroma,
            Log2MinPcmCbSize = log2MinPcm,
            Log2MaxPcmCbSize = log2MaxPcm,
            PcmLoopFilterDisabled = pcmLoopFilterDisabled,
            ShortTermSets = sets,
            LongTermRefPicsPresent = longTerm,
            LongTermPictures = longTermPictures,
            TemporalMvpEnabled = temporalMvp,
            StrongIntraSmoothingEnabled = strongSmoothing,
            Vui = vui,
        };
    }

    // 8 to 16 is a legal depth (7.4.3.2.1); 8 to 10 is decoded (D2).
    private static int BitDepth(ref HevcBitReader reader, string name)
    {
        uint minus8 = reader.Ue(name);
        if (minus8 > 8)
            throw Malformed($"{name} is above 8");
        if (minus8 > 2)
            throw new UnsupportedFormatException("HEVC sample depths above 10 bits are not decoded.");
        return (int)minus8 + 8;
    }

    private static MalformedFileException Malformed(string what) => new($"An HEVC SPS's {what}.");
}
