using System.Text.Json.Nodes;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// av1_headers.py's record of a stream, built from the C# readers: the same walk over temporal units and OBUs as its
// read_record, and every syntax element and derived value under the specification's name, present exactly where its
// Syntax class stores one. Values come from the readers; which keys exist follows the syntax's conditions on them.
// The walk ends after the first inter frame: the reader leaves its refresh flags unread, as the decoder refuses it,
// so the reference slots a later show_existing_frame reads are unknown.
internal static class Av1HeaderRecord
{
    internal static JsonObject Read(byte[] file)
    {
        var record = new JsonObject { ["sequence"] = null, ["frames"] = new JsonArray() };
        var frames = (JsonArray)record["frames"]!;
        SequenceHeader? sequence = null;
        JsonObject? sequenceRecord = null;
        var state = new FrameHeaderState();
        int unitIndex = 0;
        foreach (byte[] unit in IvfFile.Units(file))
        {
            var obus = new List<Obu>();
            for (int at = 0; at < unit.Length; at = obus[^1].End)
                obus.Add(ObuReader.Read(unit, at));
            FrameHeader? current = null;
            int nextStartTile = 0;
            for (int index = 0; index < obus.Count; index++)
            {
                Obu obu = obus[index];
                ReadOnlySpan<byte> payload = unit.AsSpan(obu.PayloadOffset, obu.PayloadLength);
                switch (obu.Type)
                {
                    case ObuType.SequenceHeader:
                        SequenceHeader parsed = SequenceHeaderReader.Read(payload);
                        JsonObject parsedRecord = Sequence(parsed);
                        if (sequenceRecord is not null && !JsonNode.DeepEquals(sequenceRecord, parsedRecord))
                        {
                            if (record["sequence_changes"] is not JsonArray changes)
                                record["sequence_changes"] = changes = [];
                            changes.Add(new JsonObject { ["unit"] = unitIndex, ["sequence"] = parsedRecord.DeepClone() });
                        }

                        sequence = parsed;
                        sequenceRecord = parsedRecord;
                        record["sequence"] = parsedRecord.DeepClone();
                        break;
                    case ObuType.FrameHeader or ObuType.Frame or ObuType.RedundantFrameHeader:
                        if (obu.Type == ObuType.RedundantFrameHeader || (obu.Type == ObuType.FrameHeader && current is not null))
                            break;
                        if (sequence is null)
                            throw new InvalidDataException("a frame header precedes the sequence header");
                        bool frameObu = obu.Type == ObuType.Frame;
                        FrameHeader header = FrameHeaderReader.Read(
                            payload,
                            sequence,
                            state,
                            obu.TemporalId,
                            obu.SpatialId,
                            frameObu,
                            out int headerBytes
                        );
                        JsonObject frame = Frame(header, sequence, obu);
                        frame["unit"] = unitIndex;
                        frame["obu"] = index;
                        frame["temporal_id"] = obu.TemporalId;
                        frame["spatial_id"] = obu.SpatialId;
                        frame["tile_groups"] = 0;
                        frames.Add(frame);
                        current = null;
                        if (header.IsInter)
                        {
                            record["units"] = unitIndex + 1;
                            return record;
                        }

                        state.Refresh(header, sequence);
                        if (header.ShowExistingFrame)
                            break;
                        current = header;
                        nextStartTile = 0;
                        if (frameObu)
                            current = TileGroup(frame, current, payload, headerBytes, ref nextStartTile, true);
                        break;
                    case ObuType.TileGroup when current is not null:
                        current = TileGroup((JsonObject)frames[^1]!, current, payload, 0, ref nextStartTile, false);
                        break;
                }
            }

            unitIndex++;
        }

        record["units"] = unitIndex;
        return record;
    }

    private static FrameHeader? TileGroup(
        JsonObject frame,
        FrameHeader header,
        ReadOnlySpan<byte> payload,
        int offset,
        ref int nextStartTile,
        bool implicitStart
    )
    {
        TileGroup group = FrameHeaderReader.ReadTileGroup(payload, offset, header, nextStartTile, implicitStart);
        frame["tile_groups"] = frame["tile_groups"]!.GetValue<int>() + 1;
        nextStartTile = group.End + 1;
        return group.End == header.Tiles.Count - 1 ? null : header;
    }

    private static int I(bool value) => value ? 1 : 0;

    private static JsonArray Ints(IEnumerable<int> values) => [.. values.Select(v => (JsonNode)v)];

    private static JsonArray Flags(IEnumerable<bool> values) => Ints(values.Select(I));

    // An array the Syntax class fills by index: null where no index was stored.
    private static JsonArray Sparse(int length, Func<int, bool> stored, Func<int, JsonNode> value)
    {
        int last = -1;
        for (int i = 0; i < length; i++)
        {
            if (stored(i))
                last = i;
        }

        var array = new JsonArray();
        for (int i = 0; i <= last; i++)
            array.Add(stored(i) ? value(i) : null);
        return array;
    }

    private static JsonObject Sequence(SequenceHeader s)
    {
        var v = new JsonObject
        {
            ["seq_profile"] = s.Profile,
            ["still_picture"] = I(s.StillPicture),
            ["reduced_still_picture_header"] = I(s.ReducedStillPictureHeader),
        };
        OperatingPoint[] ops = s.OperatingPoints;
        if (s.ReducedStillPictureHeader)
        {
            v["timing_info_present_flag"] = 0;
            v["decoder_model_info_present_flag"] = 0;
            v["initial_display_delay_present_flag"] = 0;
            v["operating_points_cnt_minus_1"] = 0;
            v["operating_point_idc"] = Ints([0]);
            v["seq_level_idx"] = Ints([ops[0].SeqLevelIdx]);
            v["seq_tier"] = Ints([0]);
            v["decoder_model_present_for_this_op"] = Ints([0]);
            v["initial_display_delay_present_for_this_op"] = Ints([0]);
        }
        else
        {
            v["timing_info_present_flag"] = I(s.TimingInfoPresent);
            if (s.TimingInfoPresent)
            {
                v["num_units_in_display_tick"] = s.NumUnitsInDisplayTick;
                v["time_scale"] = s.TimeScale;
                v["equal_picture_interval"] = I(s.EqualPictureInterval);
                if (s.EqualPictureInterval)
                    v["num_ticks_per_picture_minus_1"] = s.NumTicksPerPictureMinus1;
            }

            v["decoder_model_info_present_flag"] = I(s.DecoderModelInfoPresent);
            if (s.DecoderModelInfoPresent)
            {
                v["buffer_delay_length_minus_1"] = s.BufferDelayLengthMinus1;
                v["num_units_in_decoding_tick"] = s.NumUnitsInDecodingTick;
                v["buffer_removal_time_length_minus_1"] = s.BufferRemovalTimeLengthMinus1;
                v["frame_presentation_time_length_minus_1"] = s.FramePresentationTimeLengthMinus1;
            }

            v["initial_display_delay_present_flag"] = I(s.InitialDisplayDelayPresent);
            v["operating_points_cnt_minus_1"] = ops.Length - 1;
            v["operating_point_idc"] = Ints(ops.Select(o => o.Idc));
            v["seq_level_idx"] = Ints(ops.Select(o => o.SeqLevelIdx));
            v["seq_tier"] = Ints(ops.Select(o => o.SeqTier));
            v["decoder_model_present_for_this_op"] = Flags(ops.Select(o => o.DecoderModelPresent));
            bool Model(int i) => ops[i].DecoderModelPresent;
            if (ops.Any(o => o.DecoderModelPresent))
            {
                v["decoder_buffer_delay"] = Sparse(ops.Length, Model, i => ops[i].DecoderBufferDelay);
                v["encoder_buffer_delay"] = Sparse(ops.Length, Model, i => ops[i].EncoderBufferDelay);
                v["low_delay_mode_flag"] = Sparse(ops.Length, Model, i => I(ops[i].LowDelayModeFlag));
            }

            if (s.InitialDisplayDelayPresent)
            {
                v["initial_display_delay_present_for_this_op"] = Flags(ops.Select(o => o.InitialDisplayDelayPresent));
                if (ops.Any(o => o.InitialDisplayDelayPresent))
                {
                    v["initial_display_delay_minus_1"] = Sparse(
                        ops.Length,
                        i => ops[i].InitialDisplayDelayPresent,
                        i => ops[i].InitialDisplayDelayMinus1
                    );
                }
            }
        }

        v["frame_width_bits_minus_1"] = s.FrameWidthBits - 1;
        v["frame_height_bits_minus_1"] = s.FrameHeightBits - 1;
        v["max_frame_width_minus_1"] = s.MaxFrameWidth - 1;
        v["max_frame_height_minus_1"] = s.MaxFrameHeight - 1;
        v["frame_id_numbers_present_flag"] = I(s.FrameIdNumbersPresent);
        if (s.FrameIdNumbersPresent)
        {
            v["delta_frame_id_length_minus_2"] = s.DeltaFrameIdLengthMinus2;
            v["additional_frame_id_length_minus_1"] = s.AdditionalFrameIdLengthMinus1;
        }

        v["use_128x128_superblock"] = I(s.Use128x128Superblock);
        v["enable_filter_intra"] = I(s.EnableFilterIntra);
        v["enable_intra_edge_filter"] = I(s.EnableIntraEdgeFilter);
        v["enable_interintra_compound"] = I(s.EnableInterintraCompound);
        v["enable_masked_compound"] = I(s.EnableMaskedCompound);
        v["enable_warped_motion"] = I(s.EnableWarpedMotion);
        v["enable_dual_filter"] = I(s.EnableDualFilter);
        v["enable_order_hint"] = I(s.EnableOrderHint);
        v["enable_jnt_comp"] = I(s.EnableJntComp);
        v["enable_ref_frame_mvs"] = I(s.EnableRefFrameMvs);
        if (!s.ReducedStillPictureHeader)
        {
            v["seq_choose_screen_content_tools"] = I(s.SeqChooseScreenContentTools);
            if (s.SeqForceScreenContentTools > 0)
                v["seq_choose_integer_mv"] = I(s.SeqChooseIntegerMv);
            if (s.EnableOrderHint)
                v["order_hint_bits_minus_1"] = s.OrderHintBits - 1;
        }

        v["seq_force_screen_content_tools"] = s.SeqForceScreenContentTools;
        v["seq_force_integer_mv"] = s.SeqForceIntegerMv;
        v["OrderHintBits"] = s.OrderHintBits;
        v["enable_superres"] = I(s.EnableSuperres);
        v["enable_cdef"] = I(s.EnableCdef);
        v["enable_restoration"] = I(s.EnableRestoration);

        v["high_bitdepth"] = I(s.HighBitdepth);
        if (s.Profile == 2 && s.HighBitdepth)
            v["twelve_bit"] = I(s.TwelveBit);
        v["BitDepth"] = s.BitDepth;
        v["mono_chrome"] = I(s.MonoChrome);
        v["NumPlanes"] = s.NumPlanes;
        v["color_description_present_flag"] = I(s.ColorDescriptionPresent);
        v["color_primaries"] = s.ColorPrimaries;
        v["transfer_characteristics"] = s.TransferCharacteristics;
        v["matrix_coefficients"] = s.MatrixCoefficients;
        v["color_range"] = I(s.ColorRange);
        v["subsampling_x"] = s.SubsamplingX;
        v["subsampling_y"] = s.SubsamplingY;
        bool srgb = s.ColorPrimaries == 1 && s.TransferCharacteristics == 13 && s.MatrixCoefficients == 0;
        if (s.MonoChrome || (!srgb && s.SubsamplingX != 0 && s.SubsamplingY != 0))
            v["chroma_sample_position"] = s.ChromaSamplePosition;
        v["separate_uv_delta_q"] = I(s.SeparateUvDeltaQ);
        v["film_grain_params_present"] = I(s.FilmGrainParamsPresent);
        return v;
    }

    private static JsonObject Frame(FrameHeader h, SequenceHeader s, Obu obu)
    {
        var v = new JsonObject();
        if (h.ShowExistingFrame)
        {
            v["show_existing_frame"] = 1;
            v["frame_to_show_map_idx"] = h.FrameToShowMapIdx;
            if (s.DecoderModelInfoPresent && !s.EqualPictureInterval)
                v["frame_presentation_time"] = h.FramePresentationTime;
            v["refresh_frame_flags"] = h.RefreshFrameFlags;
            if (s.FrameIdNumbersPresent)
                v["display_frame_id"] = h.DisplayFrameId;
            v["frame_type"] = h.FrameType;
            if (s.FilmGrainParamsPresent)
                v["film_grain_params"] = FilmGrain(h.FilmGrain);
            return v;
        }

        v["show_existing_frame"] = 0;
        v["frame_type"] = h.FrameType;
        v["FrameIsIntra"] = I(h.FrameIsIntra);
        v["show_frame"] = I(h.ShowFrame);
        if (!s.ReducedStillPictureHeader && h.ShowFrame && s.DecoderModelInfoPresent && !s.EqualPictureInterval)
            v["frame_presentation_time"] = h.FramePresentationTime;
        v["showable_frame"] = I(h.ShowableFrame);
        v["error_resilient_mode"] = I(h.ErrorResilientMode);
        if (h.IsInter)
        {
            v["inter"] = true;
            return v;
        }

        v["disable_cdf_update"] = I(h.DisableCdfUpdate);
        v["allow_screen_content_tools"] = I(h.AllowScreenContentTools);
        v["force_integer_mv"] = I(h.ForceIntegerMv);
        v["ForceIntegerMv"] = 1;
        v["current_frame_id"] = h.CurrentFrameId;
        v["frame_size_override_flag"] = I(h.FrameSizeOverrideFlag);
        v["order_hint"] = h.OrderHint;
        v["primary_ref_frame"] = h.PrimaryRefFrame;
        if (s.DecoderModelInfoPresent)
        {
            v["buffer_removal_time_present_flag"] = I(h.BufferRemovalTimePresent);
            OperatingPoint[] ops = s.OperatingPoints;
            bool Coded(int i) =>
                ops[i].DecoderModelPresent && FrameHeaderReader.BufferRemovalTimeCoded(ops[i].Idc, obu.TemporalId, obu.SpatialId);
            if (h.BufferRemovalTimePresent && Enumerable.Range(0, ops.Length).Any(Coded))
                v["buffer_removal_time"] = Sparse(ops.Length, Coded, i => h.BufferRemovalTime[i]);
        }

        v["allow_intrabc"] = I(h.AllowIntrabc);
        v["refresh_frame_flags"] = h.RefreshFrameFlags;
        if (h.RefOrderHint is not null)
            v["ref_order_hint"] = Ints(h.RefOrderHint);

        v["frame_width_minus_1"] = h.UpscaledWidth - 1;
        v["frame_height_minus_1"] = h.FrameHeight - 1;
        v["FrameWidth"] = h.FrameWidth;
        v["FrameHeight"] = h.FrameHeight;
        v["use_superres"] = I(h.UseSuperres);
        if (h.UseSuperres)
            v["coded_denom"] = h.SuperresDenom - 9;
        v["SuperresDenom"] = h.SuperresDenom;
        v["UpscaledWidth"] = h.UpscaledWidth;
        v["MiCols"] = h.MiCols;
        v["MiRows"] = h.MiRows;
        v["render_and_frame_size_different"] = I(h.RenderAndFrameSizeDifferent);
        if (h.RenderAndFrameSizeDifferent)
        {
            v["render_width_minus_1"] = h.RenderWidth - 1;
            v["render_height_minus_1"] = h.RenderHeight - 1;
        }

        v["RenderWidth"] = h.RenderWidth;
        v["RenderHeight"] = h.RenderHeight;
        v["disable_frame_end_update_cdf"] = I(h.DisableFrameEndUpdateCdf);
        Tiles(v, h, s);
        Quantization(v, h, s);
        Segmentation(v, h);

        v["delta_q_present"] = I(h.DeltaQPresent);
        v["delta_q_res"] = h.DeltaQResLog2;
        v["delta_lf_present"] = I(h.DeltaLfPresent);
        v["delta_lf_res"] = h.DeltaLfResLog2;
        v["delta_lf_multi"] = I(h.DeltaLfMulti);
        v["LosslessArray"] = Flags(h.Lossless);
        v["CodedLossless"] = I(h.CodedLossless);
        v["AllLossless"] = I(h.AllLossless);
        Filters(v, h, s);
        if (!h.CodedLossless)
            v["tx_mode_select"] = I(h.TxMode == TxMode.Select);
        v["TxMode"] = h.TxMode switch
        {
            TxMode.Only4x4 => "ONLY_4X4",
            TxMode.Select => "TX_MODE_SELECT",
            _ => "TX_MODE_LARGEST",
        };
        v["reference_select"] = 0;
        v["skip_mode_present"] = 0;
        v["allow_warped_motion"] = 0;
        v["reduced_tx_set"] = I(h.ReducedTxSet);
        v["film_grain_params"] = FilmGrain(h.FilmGrain);
        return v;
    }

    private static void Tiles(JsonObject v, FrameHeader h, SequenceHeader s)
    {
        TileInfo t = h.Tiles;
        int sbShift = s.Use128x128Superblock ? 5 : 4;
        v["uniform_tile_spacing_flag"] = I(t.UniformSpacing);
        if (t.UniformSpacing)
        {
            AddIncrements(v, "increment_tile_cols_log2", t.MinLog2Cols, t.ColsLog2, t.MaxLog2Cols);
            AddIncrements(v, "increment_tile_rows_log2", t.MinLog2Rows, t.RowsLog2, t.MaxLog2Rows);
        }
        else
        {
            v["width_in_sbs_minus_1"] = Ints(SizesInSb(t.MiColStarts, sbShift));
            v["height_in_sbs_minus_1"] = Ints(SizesInSb(t.MiRowStarts, sbShift));
        }

        v["TileColsLog2"] = t.ColsLog2;
        v["TileRowsLog2"] = t.RowsLog2;
        v["TileCols"] = t.Cols;
        v["TileRows"] = t.Rows;
        v["MiColStarts"] = Ints(t.MiColStarts);
        v["MiRowStarts"] = Ints(t.MiRowStarts);
        v["context_update_tile_id"] = t.ContextUpdateTileId;
        if (t.ColsLog2 > 0 || t.RowsLog2 > 0)
            v["tile_size_bytes_minus_1"] = t.TileSizeBytes - 1;
    }

    private static void AddIncrements(JsonObject v, string name, int min, int value, int max)
    {
        var bits = Enumerable.Repeat(1, value - min).ToList();
        if (value < max)
            bits.Add(0);
        if (bits.Count > 0)
            v[name] = Ints(bits);
    }

    private static IEnumerable<int> SizesInSb(int[] miStarts, int sbShift)
    {
        int sbSize = 1 << sbShift;
        for (int i = 0; i < miStarts.Length - 1; i++)
            yield return ((miStarts[i + 1] + sbSize - 1) >> sbShift) - (miStarts[i] >> sbShift) - 1;
    }

    private static void Quantization(JsonObject v, FrameHeader h, SequenceHeader s)
    {
        v["base_q_idx"] = h.BaseQIdx;
        v["DeltaQYDc_coded"] = I(h.DeltaQYDcCoded);
        v["DeltaQYDc"] = h.DeltaQYDc;
        if (s.NumPlanes > 1)
        {
            v["diff_uv_delta"] = I(h.DiffUvDelta);
            v["DeltaQUDc_coded"] = I(h.DeltaQUDcCoded);
            v["DeltaQUAc_coded"] = I(h.DeltaQUAcCoded);
            if (h.DiffUvDelta)
            {
                v["DeltaQVDc_coded"] = I(h.DeltaQVDcCoded);
                v["DeltaQVAc_coded"] = I(h.DeltaQVAcCoded);
            }
        }

        v["DeltaQUDc"] = h.DeltaQUDc;
        v["DeltaQUAc"] = h.DeltaQUAc;
        v["DeltaQVDc"] = h.DeltaQVDc;
        v["DeltaQVAc"] = h.DeltaQVAc;
        v["using_qmatrix"] = I(h.UsingQmatrix);
        if (h.UsingQmatrix)
        {
            v["qm_y"] = h.QmY;
            v["qm_u"] = h.QmU;
            v["qm_v"] = h.QmV;
        }
    }

    private static void Segmentation(JsonObject v, FrameHeader h)
    {
        v["segmentation_enabled"] = I(h.SegmentationEnabled);
        if (h.SegmentationEnabled)
        {
            v["segmentation_update_map"] = 1;
            v["segmentation_temporal_update"] = 0;
            v["segmentation_update_data"] = 1;
            v["feature_enabled"] = Flags(Enumerable.Range(0, 64).Select(k => h.FeatureEnabled[k / 8, k % 8]));
            v["feature_value"] = Ints(h.FeatureValue);
        }

        var enabled = new JsonArray();
        var data = new JsonArray();
        for (int i = 0; i < FrameHeader.MaxSegments; i++)
        {
            enabled.Add(Flags(Enumerable.Range(0, 8).Select(j => h.FeatureEnabled[i, j])));
            data.Add(Ints(Enumerable.Range(0, 8).Select(j => h.FeatureData[i, j])));
        }

        v["FeatureEnabled"] = enabled;
        v["FeatureData"] = data;
        v["LastActiveSegId"] = h.LastActiveSegId;
        v["SegIdPreSkip"] = I(h.SegIdPreSkip);
    }

    private static void Filters(JsonObject v, FrameHeader h, SequenceHeader s)
    {
        if (h.CodedLossless || h.AllowIntrabc)
        {
            v["loop_filter_level"] = Ints([0, 0, 0, 0]);
            v["loop_filter_ref_deltas"] = Ints(FrameHeader.DefaultRefDeltas);
            v["loop_filter_mode_deltas"] = Ints([0, 0]);
        }
        else
        {
            bool chroma = s.NumPlanes > 1 && (h.LoopFilterLevel[0] != 0 || h.LoopFilterLevel[1] != 0);
            v["loop_filter_level"] = Ints(h.LoopFilterLevel.Take(chroma ? 4 : 2));
            v["loop_filter_sharpness"] = h.LoopFilterSharpness;
            v["loop_filter_ref_deltas"] = Ints(h.LoopFilterRefDeltas);
            v["loop_filter_mode_deltas"] = Ints(h.LoopFilterModeDeltas);
            v["loop_filter_delta_enabled"] = I(h.LoopFilterDeltaEnabled);
            if (h.LoopFilterDeltaEnabled)
                v["loop_filter_delta_update"] = I(h.LoopFilterDeltaUpdate);
            if (h.LoopFilterDeltaUpdate)
            {
                v["update_ref_delta"] = Flags(h.UpdateRefDelta);
                v["update_mode_delta"] = Flags(h.UpdateModeDelta);
            }
        }

        if (h.CodedLossless || h.AllowIntrabc || !s.EnableCdef)
        {
            v["cdef_bits"] = 0;
            v["CdefDamping"] = 3;
        }
        else
        {
            int count = 1 << h.CdefBits;
            v["cdef_damping_minus_3"] = h.CdefDamping - 3;
            v["CdefDamping"] = h.CdefDamping;
            v["cdef_bits"] = h.CdefBits;
            v["cdef_y_pri_strength"] = Ints(h.CdefYPriStrength.Take(count));
            v["cdef_y_sec_strength"] = Ints(h.CdefYSecStrength.Take(count));
            if (s.NumPlanes > 1)
            {
                v["cdef_uv_pri_strength"] = Ints(h.CdefUvPriStrength.Take(count));
                v["cdef_uv_sec_strength"] = Ints(h.CdefUvSecStrength.Take(count));
            }
        }

        if (h.AllLossless || h.AllowIntrabc || !s.EnableRestoration)
        {
            v["FrameRestorationType"] = Ints(new int[s.NumPlanes]);
            v["UsesLr"] = 0;
            return;
        }

        v["lr_type"] = Ints(h.LrType.Take(s.NumPlanes));
        v["FrameRestorationType"] = Ints(h.FrameRestorationType.Take(s.NumPlanes));
        v["UsesLr"] = I(h.UsesLr);
        if (!h.UsesLr)
            return;
        v["lr_unit_shift"] = h.LrUnitShift;
        if (!s.Use128x128Superblock && h.LrUnitShift != 0)
            v["lr_unit_extra_shift"] = h.LrUnitExtraShift;
        bool chromaUses = h.FrameRestorationType.Skip(1).Take(s.NumPlanes - 1).Any(t => t != RestorationType.None);
        if (s.SubsamplingX != 0 && s.SubsamplingY != 0 && chromaUses)
            v["lr_uv_shift"] = h.LrUvShift;
        v["LoopRestorationSize"] = Ints(h.LoopRestorationSize);
    }

    private static JsonObject? FilmGrain(FilmGrainParams? g)
    {
        if (g is null)
            return null;
        var v = new JsonObject { ["apply_grain"] = I(g.ApplyGrain) };
        if (!g.ApplyGrain)
            return v;
        v["grain_seed"] = g.GrainSeed;
        v["update_grain"] = I(g.UpdateGrain);
        AddPoints(v, "y", g.PointsY);
        v["chroma_scaling_from_luma"] = I(g.ChromaScalingFromLuma);
        AddPoints(v, "cb", g.PointsCb);
        AddPoints(v, "cr", g.PointsCr);
        v["grain_scaling_minus_8"] = g.ScalingShift - 8;
        v["ar_coeff_lag"] = g.ArCoeffLag;
        if (g.ArCoeffsY.Length > 0)
            v["ar_coeffs_y_plus_128"] = Ints(g.ArCoeffsY.Select(c => c + 128));
        if (g.ArCoeffsCb.Length > 0)
            v["ar_coeffs_cb_plus_128"] = Ints(g.ArCoeffsCb.Select(c => c + 128));
        if (g.ArCoeffsCr.Length > 0)
            v["ar_coeffs_cr_plus_128"] = Ints(g.ArCoeffsCr.Select(c => c + 128));
        v["ar_coeff_shift_minus_6"] = g.ArCoeffShift - 6;
        v["grain_scale_shift"] = g.GrainScaleShift;
        if (g.PointsCb.Length > 0)
        {
            v["cb_mult"] = g.CbMult;
            v["cb_luma_mult"] = g.CbLumaMult;
            v["cb_offset"] = g.CbOffset;
        }

        if (g.PointsCr.Length > 0)
        {
            v["cr_mult"] = g.CrMult;
            v["cr_luma_mult"] = g.CrLumaMult;
            v["cr_offset"] = g.CrOffset;
        }

        v["overlap_flag"] = I(g.OverlapFlag);
        v["clip_to_restricted_range"] = I(g.ClipToRestrictedRange);
        return v;
    }

    private static void AddPoints(JsonObject v, string component, (int Value, int Scaling)[] points)
    {
        v[$"num_{component}_points"] = points.Length;
        if (points.Length == 0)
            return;
        v[$"point_{component}_value"] = Ints(points.Select(p => p.Value));
        v[$"point_{component}_scaling"] = Ints(points.Select(p => p.Scaling));
    }
}
