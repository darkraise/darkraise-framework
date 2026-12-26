namespace Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

// The fields of slice_segment_header(), 7.3.6.1, that an independent slice segment sends and its dependent segments
// share. Only intra slices are read: a P or B slice in an image is malformed (D2).
internal sealed class HevcSliceHeader
{
    internal int NalType { get; init; }

    internal bool PicOutput { get; init; } = true;

    internal int PicOrderCntLsb { get; init; }

    internal bool SaoLuma { get; init; }

    internal bool SaoChroma { get; init; }

    // SliceQpY, (7-54).
    internal int QpY { get; init; }

    internal int CbQpOffset { get; init; }

    internal int CrQpOffset { get; init; }

    internal bool DeblockingFilterDisabled { get; init; }

    internal int BetaOffsetDiv2 { get; init; }

    internal int TcOffsetDiv2 { get; init; }

    internal bool LoopFilterAcrossSlicesEnabled { get; init; }
}

// One slice segment's header: its own fields and the independent header it shares.
internal sealed class HevcSliceSegment
{
    private HevcSliceSegment() { }

    internal HevcPps Pps { get; private init; } = null!;

    internal HevcSliceHeader Header { get; private init; } = null!;

    internal bool FirstInPicture { get; private init; }

    internal bool Dependent { get; private init; }

    // slice_segment_address, in raster scan, and its tile scan position.
    internal int Address { get; private init; }

    internal int TileScanAddress { get; private init; }

    // The sizes of the substreams before the last one, in NAL unit bytes (entry_point_offset_minus1 + 1).
    internal int[] EntryPointOffsets { get; private init; } = [];

    // Where slice_segment_data() starts in the RBSP.
    internal int DataOffset { get; private init; }

    // previous: the picture's last slice segment so far, or null when no picture has started.
    internal static HevcSliceSegment Read(
        HevcNalUnit unit,
        Func<int, HevcPps?> ppsById,
        HevcSliceSegment? previous,
        HevcSyntaxTrace? trace
    )
    {
        var reader = new HevcBitReader(unit.Rbsp, trace);
        bool first = reader.Flag("first_slice_segment_in_pic_flag");
        if (unit.Type is >= HevcNalTypes.BlaWLp and <= HevcNalTypes.ReservedIrap23)
            reader.Flag("no_output_of_prior_pics_flag");
        uint ppsId = reader.Ue("slice_pic_parameter_set_id");
        if (ppsId > 63)
            throw Malformed("slice_pic_parameter_set_id is above 63");
        HevcPps pps = ppsById((int)ppsId) ?? throw Malformed($"PPS {ppsId} has not been sent");
        HevcSps sps = pps.Sps;

        bool dependent = false;
        int address = 0;
        if (!first)
        {
            if (previous is null)
                throw Malformed("first slice segment does not set first_slice_segment_in_pic_flag");
            if (previous.Pps.Id != pps.Id)
                throw Malformed("slice segments of one picture name different PPSs");
            if (pps.DependentSliceSegmentsEnabled)
                dependent = reader.Flag("dependent_slice_segment_flag");
            uint coded = reader.U(CeilLog2(sps.PicSizeInCtbs), "slice_segment_address");
            if (coded >= (uint)sps.PicSizeInCtbs)
                throw Malformed("slice_segment_address is not below the picture's CTB count");
            address = (int)coded;
        }

        int tileScanAddress = pps.TileScanAddress(address);
        if (!first && tileScanAddress <= previous!.TileScanAddress)
            throw Malformed("slice segments are not in increasing order of their addresses");

        HevcSliceHeader header = dependent ? previous!.Header : ReadIndependent(ref reader, unit.Type, pps);

        int[] entryPoints = [];
        if (pps.TilesEnabled || pps.EntropyCodingSyncEnabled)
            entryPoints = ReadEntryPointOffsets(ref reader, pps);

        if (pps.SliceSegmentHeaderExtensionPresent)
        {
            uint length = reader.Ue("slice_segment_header_extension_length");
            if (length > 256)
                throw Malformed("slice_segment_header_extension_length is above 256");
            for (uint i = 0; i < length; i++)
                reader.U(8, "slice_segment_header_extension_data_byte");
        }

        reader.ByteAlignment("slice segment header");
        int dataOffset = (int)(reader.Position >> 3);
        long dataBytes = unit.EscapedLength(dataOffset);
        if (dataBytes <= 0)
            throw Malformed("slice segment has no slice data");
        long substreams = 0;
        foreach (int size in entryPoints)
            substreams += size;
        if (substreams >= dataBytes)
            throw Malformed("entry points lie outside the slice segment data");

        return new HevcSliceSegment
        {
            Pps = pps,
            Header = header,
            FirstInPicture = first,
            Dependent = dependent,
            Address = address,
            TileScanAddress = tileScanAddress,
            EntryPointOffsets = entryPoints,
            DataOffset = dataOffset,
        };
    }

    private static HevcSliceHeader ReadIndependent(ref HevcBitReader reader, int nalType, HevcPps pps)
    {
        HevcSps sps = pps.Sps;
        for (int i = 0; i < pps.NumExtraSliceHeaderBits; i++)
            reader.Flag("slice_reserved_flag[]");
        uint sliceType = reader.Ue("slice_type");
        if (sliceType > 2)
            throw Malformed("slice_type is above 2");
        if (sliceType != 2)
            throw Malformed("slice is not intra, and an image is one intra picture");
        bool picOutput = !pps.OutputFlagPresent || reader.Flag("pic_output_flag");

        int pocLsb = 0;
        if (nalType is not (HevcNalTypes.IdrWRadl or HevcNalTypes.IdrNLp))
        {
            pocLsb = (int)reader.U(sps.Log2MaxPicOrderCntLsb, "slice_pic_order_cnt_lsb");
            int pictures = ReadReferencePictures(ref reader, sps);
            ReadLongTermPictures(ref reader, sps, pictures);
            if (sps.TemporalMvpEnabled)
                reader.Flag("slice_temporal_mvp_enabled_flag");
        }

        bool saoLuma = false;
        bool saoChroma = false;
        if (sps.SaoEnabled)
        {
            saoLuma = reader.Flag("slice_sao_luma_flag");
            if (sps.ChromaFormatIdc != 0)
                saoChroma = reader.Flag("slice_sao_chroma_flag");
        }

        int qpY = pps.InitQp + reader.Se("slice_qp_delta");
        if (qpY < -sps.QpBdOffsetLuma || qpY > 51)
            throw Malformed("SliceQpY is outside the depth's QP range");

        int cbOffset = 0;
        int crOffset = 0;
        if (pps.SliceChromaQpOffsetsPresent)
        {
            cbOffset = SliceChromaQpOffset(ref reader, "slice_cb_qp_offset", pps.CbQpOffset);
            crOffset = SliceChromaQpOffset(ref reader, "slice_cr_qp_offset", pps.CrQpOffset);
        }

        bool deblockingDisabled = pps.DeblockingFilterDisabled;
        int beta = pps.BetaOffsetDiv2;
        int tc = pps.TcOffsetDiv2;
        if (pps.DeblockingFilterOverrideEnabled && reader.Flag("deblocking_filter_override_flag"))
        {
            deblockingDisabled = reader.Flag("slice_deblocking_filter_disabled_flag");
            if (!deblockingDisabled)
            {
                beta = DeblockingOffset(ref reader, "slice_beta_offset_div2");
                tc = DeblockingOffset(ref reader, "slice_tc_offset_div2");
            }
        }

        bool acrossSlices = pps.LoopFilterAcrossSlicesEnabled;
        if (pps.LoopFilterAcrossSlicesEnabled && (saoLuma || saoChroma || !deblockingDisabled))
            acrossSlices = reader.Flag("slice_loop_filter_across_slices_enabled_flag");

        return new HevcSliceHeader
        {
            NalType = nalType,
            PicOutput = picOutput,
            PicOrderCntLsb = pocLsb,
            SaoLuma = saoLuma,
            SaoChroma = saoChroma,
            QpY = qpY,
            CbQpOffset = cbOffset,
            CrQpOffset = crOffset,
            DeblockingFilterDisabled = deblockingDisabled,
            BetaOffsetDiv2 = beta,
            TcOffsetDiv2 = tc,
            LoopFilterAcrossSlicesEnabled = acrossSlices,
        };
    }

    // The short-term set (coded here or chosen from the SPS's); returns its picture count.
    private static int ReadReferencePictures(ref HevcBitReader reader, HevcSps sps)
    {
        HevcShortTermRps[] sets = sps.ShortTermSets;
        if (!reader.Flag("short_term_ref_pic_set_sps_flag"))
            return HevcShortTermRps.Read(ref reader, sets.Length, sets.Length, sets, sps.MaxDecPicBufferingMinus1).NumDeltaPocs;
        if (sets.Length == 0)
            throw Malformed("short_term_ref_pic_set_sps_flag chooses from an SPS without sets");
        uint index = 0;
        if (sets.Length > 1)
        {
            index = reader.U(CeilLog2(sets.Length), "short_term_ref_pic_set_idx");
            if (index >= (uint)sets.Length)
                throw Malformed("short_term_ref_pic_set_idx is not below num_short_term_ref_pic_sets");
        }

        return sets[index].NumDeltaPocs;
    }

    private static void ReadLongTermPictures(ref HevcBitReader reader, HevcSps sps, int shortTermPictures)
    {
        if (!sps.LongTermRefPicsPresent)
            return;
        uint fromSps = 0;
        if (sps.NumLongTermRefPicsSps > 0)
        {
            fromSps = reader.Ue("num_long_term_sps");
            if (fromSps > (uint)sps.NumLongTermRefPicsSps)
                throw Malformed("num_long_term_sps is above num_long_term_ref_pics_sps");
        }

        uint coded = reader.Ue("num_long_term_pics");
        if (shortTermPictures + (long)fromSps + coded > sps.MaxDecPicBufferingMinus1)
            throw Malformed("reference pictures outnumber the DPB");
        for (uint i = 0; i < fromSps + coded; i++)
        {
            if (i < fromSps)
            {
                if (
                    sps.NumLongTermRefPicsSps > 1
                    && reader.U(CeilLog2(sps.NumLongTermRefPicsSps), "lt_idx_sps[i]") >= (uint)sps.NumLongTermRefPicsSps
                )
                    throw Malformed("lt_idx_sps is not below num_long_term_ref_pics_sps");
            }
            else
            {
                reader.U(sps.Log2MaxPicOrderCntLsb, "poc_lsb_lt");
                reader.Flag("used_by_curr_pic_lt_flag");
            }

            if (reader.Flag("delta_poc_msb_present_flag"))
                reader.Ue("delta_poc_msb_cycle_lt[i]");
        }
    }

    // 7.4.7.1: the count bounded by the substreams tiles and wavefront rows make, and every offset's bits present
    // before the offsets are stored.
    private static int[] ReadEntryPointOffsets(ref HevcBitReader reader, HevcPps pps)
    {
        HevcSps sps = pps.Sps;
        int max = pps.TilesEnabled switch
        {
            true when pps.EntropyCodingSyncEnabled => (pps.TileColumns * sps.PicHeightInCtbs) - 1,
            true => (pps.TileColumns * pps.TileRows) - 1,
            false => sps.PicHeightInCtbs - 1,
        };
        uint count = reader.Ue("num_entry_point_offsets");
        if (count > (uint)max)
            throw Malformed("num_entry_point_offsets is above the substreams the tiles and wavefront rows make");
        if (count == 0)
            return [];
        uint lengthMinus1 = reader.Ue("offset_len_minus1");
        if (lengthMinus1 > 31)
            throw Malformed("offset_len_minus1 is above 31");
        int length = (int)lengthMinus1 + 1;
        if (count * (long)length > reader.BitsLeft)
            throw Malformed("entry point offsets run past the end of the NAL unit");
        var offsets = new int[count];
        for (int i = 0; i < offsets.Length; i++)
        {
            uint minus1 = reader.U(length, "entry_point_offset_minus1");
            if (minus1 >= int.MaxValue)
                throw Malformed("entry point offset is above the NAL unit's size");
            offsets[i] = (int)minus1 + 1;
        }

        return offsets;
    }

    private static int SliceChromaQpOffset(ref HevcBitReader reader, string name, int ppsOffset)
    {
        int offset = reader.Se(name);
        if (offset is < -12 or > 12 || ppsOffset + offset is < -12 or > 12)
            throw Malformed($"{name} with its PPS offset is outside -12 to 12");
        return offset;
    }

    private static int DeblockingOffset(ref HevcBitReader reader, string name)
    {
        int offset = reader.Se(name);
        if (offset is < -6 or > 6)
            throw Malformed($"{name} is outside -6 to 6");
        return offset;
    }

    private static int CeilLog2(int value)
    {
        int bits = 0;
        while ((1 << bits) < value)
            bits++;
        return bits;
    }

    private static MalformedFileException Malformed(string what) => new($"An HEVC slice segment header's {what}.");
}
