namespace Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

// pic_parameter_set_rbsp(), 7.3.2.3, checked against the SPS it names (HevcHeaderReader reads it once that SPS is
// there), which it keeps.
internal sealed class HevcPps
{
    // A.4.2, Table A.8: MaxTileCols and MaxTileRows at the highest level.
    internal const int MaxTileColumns = 20;
    internal const int MaxTileRows = 22;

    private HevcPps() { }

    internal int Id { get; private init; }

    internal HevcSps Sps { get; private init; } = null!;

    internal bool DependentSliceSegmentsEnabled { get; private init; }

    internal bool OutputFlagPresent { get; private init; }

    internal int NumExtraSliceHeaderBits { get; private init; }

    internal bool SignDataHidingEnabled { get; private init; }

    internal bool CabacInitPresent { get; private init; }

    // 26 + init_qp_minus26.
    internal int InitQp { get; private init; }

    internal bool ConstrainedIntraPred { get; private init; }

    internal bool TransformSkipEnabled { get; private init; }

    internal bool CuQpDeltaEnabled { get; private init; }

    internal int DiffCuQpDeltaDepth { get; private init; }

    internal int CbQpOffset { get; private init; }

    internal int CrQpOffset { get; private init; }

    internal bool SliceChromaQpOffsetsPresent { get; private init; }

    internal bool TransquantBypassEnabled { get; private init; }

    internal bool TilesEnabled { get; private init; }

    internal bool EntropyCodingSyncEnabled { get; private init; }

    // colBd and rowBd of (6-3) and (6-4): tile boundaries in CTBs, one more than the tile columns and rows.
    internal int[] ColumnBoundaries { get; private init; } = [];

    internal int[] RowBoundaries { get; private init; } = [];

    internal bool LoopFilterAcrossTilesEnabled { get; private init; }

    internal bool LoopFilterAcrossSlicesEnabled { get; private init; }

    internal bool DeblockingFilterOverrideEnabled { get; private init; }

    internal bool DeblockingFilterDisabled { get; private init; }

    internal int BetaOffsetDiv2 { get; private init; }

    internal int TcOffsetDiv2 { get; private init; }

    // The PPS's own lists, or null to use the SPS's.
    internal HevcScalingList? ScalingList { get; private init; }

    internal int Log2ParallelMergeLevel { get; private init; }

    // num_ref_idx_l0_default_active_minus1 and num_ref_idx_l1_default_active_minus1, plus 1.
    internal int DefaultReferences0 { get; private init; }

    internal int DefaultReferences1 { get; private init; }

    internal bool WeightedPred { get; private init; }

    internal bool WeightedBipred { get; private init; }

    internal bool ListsModificationPresent { get; private init; }

    internal bool SliceSegmentHeaderExtensionPresent { get; private init; }

    internal int TileColumns => ColumnBoundaries.Length - 1;

    internal int TileRows => RowBoundaries.Length - 1;

    internal static HevcPps Read(HevcNalUnit unit, ReadOnlySpan<HevcSps?> spss, HevcSyntaxTrace? trace)
    {
        var reader = new HevcBitReader(unit.Rbsp, trace);
        uint id = reader.Ue("pps_pic_parameter_set_id");
        if (id > 63)
            throw Malformed("pps_pic_parameter_set_id is above 63");
        uint spsId = reader.Ue("pps_seq_parameter_set_id");
        if (spsId > 15)
            throw Malformed("pps_seq_parameter_set_id is above 15");
        HevcSps sps = spss[(int)spsId] ?? throw Malformed($"SPS {spsId} has not been sent");

        bool dependentSlices = reader.Flag("dependent_slice_segments_enabled_flag");
        bool outputFlag = reader.Flag("output_flag_present_flag");
        int extraBits = (int)reader.U(3, "num_extra_slice_header_bits");
        bool signHiding = reader.Flag("sign_data_hiding_enabled_flag");
        bool cabacInit = reader.Flag("cabac_init_present_flag");
        uint references0 = reader.Ue("num_ref_idx_l0_default_active_minus1");
        if (references0 > 14 || reader.Ue("num_ref_idx_l1_default_active_minus1") is var references1 && references1 > 14)
            throw Malformed("default reference index count is above 15");
        int initQpMinus26 = reader.Se("init_qp_minus26");
        if (initQpMinus26 < -(26 + sps.QpBdOffsetLuma) || initQpMinus26 > 25)
            throw Malformed("init_qp_minus26 is outside the depth's QP range");
        bool constrainedIntra = reader.Flag("constrained_intra_pred_flag");
        bool transformSkip = reader.Flag("transform_skip_enabled_flag");
        bool cuQpDelta = reader.Flag("cu_qp_delta_enabled_flag");
        int diffCuQpDeltaDepth = 0;
        if (cuQpDelta)
        {
            uint depth = reader.Ue("diff_cu_qp_delta_depth");
            if (depth > (uint)(sps.Log2CtbSize - sps.Log2MinCbSize))
                throw Malformed("diff_cu_qp_delta_depth is above the coding tree's depth");
            diffCuQpDeltaDepth = (int)depth;
        }

        int cbOffset = ChromaQpOffset(ref reader, "pps_cb_qp_offset");
        int crOffset = ChromaQpOffset(ref reader, "pps_cr_qp_offset");
        bool sliceChromaOffsets = reader.Flag("pps_slice_chroma_qp_offsets_present_flag");
        bool weightedPred = reader.Flag("weighted_pred_flag");
        bool weightedBipred = reader.Flag("weighted_bipred_flag");
        bool bypass = reader.Flag("transquant_bypass_enabled_flag");
        bool tiles = reader.Flag("tiles_enabled_flag");
        bool sync = reader.Flag("entropy_coding_sync_enabled_flag");

        int[] columns = [0, sps.PicWidthInCtbs];
        int[] rows = [0, sps.PicHeightInCtbs];
        bool acrossTiles = true;
        if (tiles)
        {
            uint columnsMinus1 = reader.Ue("num_tile_columns_minus1");
            uint rowsMinus1 = reader.Ue("num_tile_rows_minus1");
            if (columnsMinus1 >= MaxTileColumns || columnsMinus1 >= (uint)sps.PicWidthInCtbs)
                throw Malformed("num_tile_columns_minus1 is not below the picture's CTB columns and 20");
            if (rowsMinus1 >= MaxTileRows || rowsMinus1 >= (uint)sps.PicHeightInCtbs)
                throw Malformed("num_tile_rows_minus1 is not below the picture's CTB rows and 22");
            bool uniform = reader.Flag("uniform_spacing_flag");
            columns = Boundaries(ref reader, uniform, (int)columnsMinus1 + 1, sps.PicWidthInCtbs, "column_width_minus1");
            rows = Boundaries(ref reader, uniform, (int)rowsMinus1 + 1, sps.PicHeightInCtbs, "row_height_minus1");
            acrossTiles = reader.Flag("loop_filter_across_tiles_enabled_flag");
        }

        bool acrossSlices = reader.Flag("pps_loop_filter_across_slices_enabled_flag");
        bool overrideEnabled = false;
        bool deblockingDisabled = false;
        int beta = 0;
        int tc = 0;
        if (reader.Flag("deblocking_filter_control_present_flag"))
        {
            overrideEnabled = reader.Flag("deblocking_filter_override_enabled_flag");
            deblockingDisabled = reader.Flag("pps_deblocking_filter_disabled_flag");
            if (!deblockingDisabled)
            {
                beta = DeblockingOffset(ref reader, "pps_beta_offset_div2");
                tc = DeblockingOffset(ref reader, "pps_tc_offset_div2");
            }
        }

        HevcScalingList? scalingList = null;
        if (reader.Flag("pps_scaling_list_data_present_flag"))
        {
            if (!sps.ScalingListEnabled)
                throw Malformed("scaling list data is sent while the SPS turns scaling lists off");
            scalingList = HevcScalingList.Read(ref reader);
        }

        bool listsModification = reader.Flag("lists_modification_present_flag");
        uint mergeLevelMinus2 = reader.Ue("log2_parallel_merge_level_minus2");
        if (mergeLevelMinus2 > (uint)(sps.Log2CtbSize - 2))
            throw Malformed("log2_parallel_merge_level_minus2 is above the CTB size");
        bool headerExtension = reader.Flag("slice_segment_header_extension_present_flag");

        bool extensionData = false;
        if (reader.Flag("pps_extension_present_flag"))
        {
            bool range = reader.Flag("pps_range_extension_flag");
            bool multilayer = reader.Flag("pps_multilayer_extension_flag");
            bool threeD = reader.Flag("pps_3d_extension_flag");
            bool scc = reader.Flag("pps_scc_extension_flag");
            bool isExtended = range || multilayer || threeD || scc;
            if (isExtended && !sps.IgnoresExtensions)
                throw new UnsupportedFormatException("HEVC range, multilayer, 3D and screen content extensions are not decoded.");
            extensionData = reader.U(4, "pps_extension_4bits") != 0 || isExtended;
        }

        // pps_extension_data_flag bits, if any, are ignored (7.4.3.3.1).
        if (!extensionData)
            reader.RbspTrailingBits("PPS");

        return new HevcPps
        {
            Id = (int)id,
            Sps = sps,
            DependentSliceSegmentsEnabled = dependentSlices,
            OutputFlagPresent = outputFlag,
            NumExtraSliceHeaderBits = extraBits,
            SignDataHidingEnabled = signHiding,
            CabacInitPresent = cabacInit,
            InitQp = 26 + initQpMinus26,
            ConstrainedIntraPred = constrainedIntra,
            TransformSkipEnabled = transformSkip,
            CuQpDeltaEnabled = cuQpDelta,
            DiffCuQpDeltaDepth = diffCuQpDeltaDepth,
            CbQpOffset = cbOffset,
            CrQpOffset = crOffset,
            SliceChromaQpOffsetsPresent = sliceChromaOffsets,
            TransquantBypassEnabled = bypass,
            TilesEnabled = tiles,
            EntropyCodingSyncEnabled = sync,
            ColumnBoundaries = columns,
            RowBoundaries = rows,
            LoopFilterAcrossTilesEnabled = acrossTiles,
            LoopFilterAcrossSlicesEnabled = acrossSlices,
            DeblockingFilterOverrideEnabled = overrideEnabled,
            DeblockingFilterDisabled = deblockingDisabled,
            BetaOffsetDiv2 = beta,
            TcOffsetDiv2 = tc,
            ScalingList = scalingList,
            Log2ParallelMergeLevel = (int)mergeLevelMinus2 + 2,
            DefaultReferences0 = (int)references0 + 1,
            DefaultReferences1 = (int)references1 + 1,
            WeightedPred = weightedPred,
            WeightedBipred = weightedBipred,
            ListsModificationPresent = listsModification,
            SliceSegmentHeaderExtensionPresent = headerExtension,
        };
    }

    // CtbAddrRsToTs, (6-5): a CTB's position in tile scan from its raster address.
    internal int TileScanAddress(int rasterAddress)
    {
        int widthInCtbs = ColumnBoundaries[^1];
        int x = rasterAddress % widthInCtbs;
        int y = rasterAddress / widthInCtbs;
        int tileX = 0;
        while (x >= ColumnBoundaries[tileX + 1])
            tileX++;
        int tileY = 0;
        while (y >= RowBoundaries[tileY + 1])
            tileY++;
        int tileHeight = RowBoundaries[tileY + 1] - RowBoundaries[tileY];
        int tileWidth = ColumnBoundaries[tileX + 1] - ColumnBoundaries[tileX];
        return (RowBoundaries[tileY] * widthInCtbs)
            + (ColumnBoundaries[tileX] * tileHeight)
            + ((y - RowBoundaries[tileY]) * tileWidth)
            + (x - ColumnBoundaries[tileX]);
    }

    // (6-3) and (6-4); explicit sizes leave the last tile at least one CTB.
    private static int[] Boundaries(ref HevcBitReader reader, bool uniform, int count, int picInCtbs, string name)
    {
        var boundaries = new int[count + 1];
        for (int i = 0; i < count; i++)
        {
            if (uniform)
            {
                boundaries[i + 1] = ((i + 1) * picInCtbs) / count;
                continue;
            }

            if (i == count - 1)
            {
                boundaries[i + 1] = picInCtbs;
                break;
            }

            uint minus1 = reader.Ue(name);
            if (minus1 >= (uint)(picInCtbs - boundaries[i] - 1))
                throw Malformed($"explicit tile sizes ({name}) leave no CTB for the last tile");
            boundaries[i + 1] = boundaries[i] + (int)minus1 + 1;
        }

        return boundaries;
    }

    private static int ChromaQpOffset(ref HevcBitReader reader, string name)
    {
        int offset = reader.Se(name);
        if (offset is < -12 or > 12)
            throw Malformed($"{name} is outside -12 to 12");
        return offset;
    }

    private static int DeblockingOffset(ref HevcBitReader reader, string name)
    {
        int offset = reader.Se(name);
        if (offset is < -6 or > 6)
            throw Malformed($"{name} is outside -6 to 6");
        return offset;
    }

    private static MalformedFileException Malformed(string what) => new($"An HEVC PPS's {what}.");
}
