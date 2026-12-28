// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/decoder/decodeframe.c, av1/decoder/obu.c, av1/common/tile_common.c, av1/common/resize.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;

// One tile group: its first and last tile and each tile's data, as offsets into the OBU payload it was read from.
internal sealed record TileGroup(int Start, int End, (int Offset, int Length)[] Tiles);

// decodeframe.c read_uncompressed_header and its readers, and
// obu.c read_tile_group_header with decodeframe.c get_tile_buffers. libaom's AOM_CODEC_UNSUP_BITSTREAM is
// UnsupportedFormatException, AOM_CODEC_CORRUPT_FRAME MalformedFileException.
internal static partial class FrameHeaderReader
{
    private const int MaxTileWidth = 4096;

    private const int MaxTileArea = 4096 * 2304;

    private const int MaxTileCols = 64;

    private const int MaxTileRows = 64;

    private const int SuperresNumerator = 8;

    private const int SuperresDenominatorMin = 9;

    // av1_seg_feature_data_max and whether each feature is signed (av1/common/seg_common.c).
    private static readonly int[] s_featureMax = [255, 63, 63, 63, 63, 7, 0, 0];

    private static readonly int[] s_featureBits = [8, 6, 6, 6, 6, 3, 0, 0];

    private static readonly bool[] s_featureSigned = [true, true, true, true, true, false, false, false];

    // SEG_LVL_REF_FRAME: the first feature read before the skip flag.
    private const int SegLevelRefFrame = 5;

    // The lr_type code to RestorationType.
    private static readonly int[] s_remapLrType =
    [
        RestorationType.None,
        RestorationType.Switchable,
        RestorationType.Wiener,
        RestorationType.Sgrproj,
    ];

    // The frame header at the start of an OBU payload. frameObu: an OBU_FRAME, whose header is followed by byte
    // alignment and its tile group, which starts at headerBytes; otherwise the payload is an OBU_FRAME_HEADER and the
    // header ends with trailing bits and zero padding. The state's frame id checks and validity change as libaom's do;
    // its slots change only through FrameHeaderState.Refresh.
    internal static FrameHeader Read(
        ReadOnlySpan<byte> payload,
        SequenceHeader sequence,
        FrameHeaderState state,
        int temporalId,
        int spatialId,
        bool frameObu,
        out int headerBytes
    )
    {
        ArgumentNullException.ThrowIfNull(sequence);
        ArgumentNullException.ThrowIfNull(state);
        var r = new BitReader(payload);
        var h = new FrameHeader { SpatialId = spatialId };
        ReadUncompressedHeader(ref r, h, sequence, state, temporalId, spatialId);
        if (frameObu)
        {
            if (h.ShowExistingFrame)
                throw new UnsupportedFormatException("An AV1 frame OBU cannot show an existing frame.");
            r.ByteAlignment();
            headerBytes = r.BytesRead;
            return h;
        }

        r.CheckTrailingBits();
        headerBytes = r.BytesRead;
        ObuReader.CheckPadding(payload, headerBytes);
        return h;
    }

    // A tile group starting at offset of an OBU payload (0 for OBU_TILE_GROUP, the header's size for OBU_FRAME, whose
    // tile_start_and_end_present_flag must be 0). nextStartTile is the tile after the frame's previous tile group.
    internal static TileGroup ReadTileGroup(
        ReadOnlySpan<byte> payload,
        int offset,
        FrameHeader header,
        int nextStartTile,
        bool tileStartImplicit
    )
    {
        ArgumentNullException.ThrowIfNull(header);
        TileInfo tiles = header.Tiles;
        var r = new BitReader(payload[offset..]);
        int count = tiles.Count;
        bool startAndEndPresent = false;
        if (count > 1)
        {
            startAndEndPresent = r.ReadFlag();
            if (tileStartImplicit && startAndEndPresent)
                throw new UnsupportedFormatException("An AV1 frame OBU's tile_start_and_end_present_flag must be 0.");
        }

        int start = 0;
        int end = count - 1;
        if (startAndEndPresent)
        {
            int bits = tiles.ColsLog2 + tiles.RowsLog2;
            start = r.ReadLiteral(bits);
            end = r.ReadLiteral(bits);
        }

        if (start != nextStartTile)
            throw new MalformedFileException($"AV1 tg_start ({start}) must be equal to {nextStartTile}.");
        if (start > end)
            throw new MalformedFileException($"AV1 tg_end ({end}) must be greater than or equal to tg_start ({start}).");
        if (end >= count)
            throw new MalformedFileException($"AV1 tg_end ({end}) must be less than NumTiles ({count}).");
        r.ByteAlignment();

        int at = offset + r.BytesRead;
        var data = new (int Offset, int Length)[end - start + 1];
        for (int tile = start; tile <= end; tile++)
        {
            if (at >= payload.Length)
                throw new MalformedFileException("AV1 tile data ended before all tiles were read.");
            long size;
            if (tile == end)
            {
                size = payload.Length - at;
            }
            else
            {
                if (tiles.TileSizeBytes > payload.Length - at)
                    throw new MalformedFileException("There is not enough AV1 tile data to read a tile size.");
                size = ReadTileSize(payload.Slice(at, tiles.TileSizeBytes)) + 1L;
                at += tiles.TileSizeBytes;
                if (size > payload.Length - at)
                    throw new MalformedFileException("An AV1 tile size runs past its tile group.");
            }

            data[tile - start] = (at, (int)size);
            at += (int)size;
        }

        return new TileGroup(start, end, data);
    }

    private static uint ReadTileSize(ReadOnlySpan<byte> bytes) =>
        bytes.Length switch
        {
            1 => bytes[0],
            2 => BinaryPrimitives.ReadUInt16LittleEndian(bytes),
            3 => bytes[0] | ((uint)bytes[1] << 8) | ((uint)bytes[2] << 16),
            _ => BinaryPrimitives.ReadUInt32LittleEndian(bytes),
        };

    private static void ReadUncompressedHeader(
        ref BitReader r,
        FrameHeader h,
        SequenceHeader s,
        FrameHeaderState state,
        int temporalId,
        int spatialId
    )
    {
        if (s.ReducedStillPictureHeader)
        {
            h.FrameType = FrameType.Key;
            h.ShowFrame = true;
            h.ErrorResilientMode = true;
        }
        else
        {
            h.ShowExistingFrame = r.ReadFlag();
            if (h.ShowExistingFrame)
            {
                ReadShowExistingFrame(ref r, h, s, state);
                return;
            }

            h.FrameType = r.ReadLiteral(2);
            h.ShowFrame = r.ReadFlag();
            if (s.StillPicture && (h.FrameType != FrameType.Key || !h.ShowFrame))
                throw new MalformedFileException("AV1 still pictures must be coded as shown key frames.");
            h.ShowableFrame = h.FrameType != FrameType.Key;
            if (h.ShowFrame)
            {
                if (s.DecoderModelInfoPresent && !s.EqualPictureInterval)
                    h.FramePresentationTime = r.ReadUnsignedLiteral(s.FramePresentationTimeLengthMinus1 + 1);
            }
            else
            {
                h.ShowableFrame = r.ReadFlag();
            }

            h.ErrorResilientMode =
                h.FrameType == FrameType.Switch || (h.FrameType == FrameType.Key && h.ShowFrame) || r.ReadFlag();
        }

        if (h.FrameType == FrameType.Key && h.ShowFrame)
            Array.Clear(state.ValidForReferencing);
        h.DisableCdfUpdate = r.ReadFlag();
        h.AllowScreenContentTools =
            s.SeqForceScreenContentTools == Av1Select.Select ? r.ReadFlag() : s.SeqForceScreenContentTools != 0;
        if (h.AllowScreenContentTools)
            h.ForceIntegerMv = s.SeqForceIntegerMv == Av1Select.Select ? r.ReadFlag() : s.SeqForceIntegerMv != 0;

        if (!s.ReducedStillPictureHeader)
        {
            if (s.FrameIdNumbersPresent)
                ReadCurrentFrameId(ref r, h, s, state);
            h.FrameSizeOverrideFlag = h.FrameType == FrameType.Switch || r.ReadFlag();
            h.OrderHint = r.ReadLiteral(s.OrderHintBits);
            if (h.IsInter && !h.ErrorResilientMode)
                h.PrimaryRefFrame = r.ReadLiteral(3);
        }

        if (s.DecoderModelInfoPresent)
            ReadBufferRemovalTimes(ref r, h, s, temporalId, spatialId);

        if (h.FrameType == FrameType.Key)
        {
            h.RefreshFrameFlags = h.ShowFrame ? FrameHeader.AllFrames : r.ReadLiteral(8);
        }
        else
        {
            h.RefreshFrameFlags = h.FrameType == FrameType.Switch ? FrameHeader.AllFrames : r.ReadLiteral(8);
            if (h.FrameType == FrameType.IntraOnly && h.RefreshFrameFlags == FrameHeader.AllFrames)
                throw new UnsupportedFormatException("AV1 intra-only frames cannot have refresh flags 0xFF.");
        }

        if ((h.IsInter || h.RefreshFrameFlags != FrameHeader.AllFrames) && h.ErrorResilientMode && s.EnableOrderHint)
        {
            h.RefOrderHint = new int[FrameHeader.RefFrames];
            for (int i = 0; i < FrameHeader.RefFrames; i++)
            {
                h.RefOrderHint[i] = r.ReadLiteral(s.OrderHintBits);
                // The slot should hold another frame, which was lost (section 7.20): it may not be used.
                if (state.Slots[i] is { } held && held.OrderHint != h.RefOrderHint[i])
                    state.Slots[i] = null;
            }
        }

        FrameHeader? primary = null;
        if (h.IsInter)
            primary = ReadInterFrame(ref r, h, s, state);
        else
            ReadFrameSize(ref r, h, s);
        if (h.FrameIsIntra && h.AllowScreenContentTools && h.UpscaledWidth == h.FrameWidth)
            h.AllowIntrabc = r.ReadFlag();
        h.DisableFrameEndUpdateCdf = s.ReducedStillPictureHeader || h.DisableCdfUpdate || r.ReadFlag();

        ReadTileInfo(ref r, h, s);
        ReadQuantization(ref r, h, s);
        ReadSegmentation(ref r, h, primary);
        if (h.BaseQIdx > 0)
            h.DeltaQPresent = r.ReadFlag();
        if (h.DeltaQPresent)
        {
            h.DeltaQResLog2 = r.ReadLiteral(2);
            if (!h.AllowIntrabc)
                h.DeltaLfPresent = r.ReadFlag();
            if (h.DeltaLfPresent)
            {
                h.DeltaLfResLog2 = r.ReadLiteral(2);
                h.DeltaLfMulti = r.ReadFlag();
            }
        }

        SetLossless(h);
        ReadLoopFilter(ref r, h, s, primary);
        ReadCdef(ref r, h, s);
        ReadRestoration(ref r, h, s);
        h.TxMode =
            h.CodedLossless ? TxMode.Only4x4
            : r.ReadFlag() ? TxMode.Select
            : TxMode.Largest;
        if (h.IsInter)
            ReadReferenceModes(ref r, h, s);
        h.ReducedTxSet = r.ReadFlag();
        if (h.IsInter)
            ReadGlobalMotion(ref r, h, primary);
        if (s.FilmGrainParamsPresent && (h.ShowFrame || h.ShowableFrame))
            h.FilmGrain = ReadFilmGrain(ref r, h, s, state);
    }

    // The show_existing_frame branch, with show_existing_frame_reset's frame id for a key frame.
    private static void ReadShowExistingFrame(ref BitReader r, FrameHeader h, SequenceHeader s, FrameHeaderState state)
    {
        h.FrameToShowMapIdx = r.ReadLiteral(3);
        ReferenceSlotHeader slot =
            state.Slots[h.FrameToShowMapIdx]
            ?? throw new MalformedFileException("An AV1 reference slot shown again holds no decoded frame.");
        if (s.DecoderModelInfoPresent && !s.EqualPictureInterval)
            h.FramePresentationTime = r.ReadUnsignedLiteral(s.FramePresentationTimeLengthMinus1 + 1);
        if (s.FrameIdNumbersPresent)
        {
            h.DisplayFrameId = r.ReadLiteral(s.FrameIdLength);
            if (h.DisplayFrameId != slot.FrameId || !state.ValidForReferencing[h.FrameToShowMapIdx])
                throw new MalformedFileException("An AV1 reference buffer's frame id does not match.");
        }

        h.ShowFrame = true;
        h.FrameType = slot.FrameType;
        h.OrderHint = slot.OrderHint;
        if (!slot.Showable)
            throw new UnsupportedFormatException("An AV1 reference slot shown again does not hold a showable frame.");
        h.FilmGrain = slot.FilmGrain;
        if (h.FrameType == FrameType.Key)
        {
            h.RefreshFrameFlags = FrameHeader.AllFrames;
            h.CurrentFrameId = slot.FrameId;
            state.CurrentFrameId = slot.FrameId;
        }
    }

    // current_frame_id with libaom's conformance check and the frame ids that make a slot invalid for referencing.
    private static void ReadCurrentFrameId(ref BitReader r, FrameHeader h, SequenceHeader s, FrameHeaderState state)
    {
        int idLength = s.FrameIdLength;
        int diffLength = s.DeltaFrameIdLengthMinus2 + 2;
        bool havePrevious = state.DecodedFrame && !(h.FrameType == FrameType.Key && h.ShowFrame);
        int previous = state.CurrentFrameId;
        h.CurrentFrameId = r.ReadLiteral(idLength);
        state.CurrentFrameId = h.CurrentFrameId;
        int current = h.CurrentFrameId;
        if (havePrevious)
        {
            int diff = current > previous ? current - previous : (1 << idLength) + current - previous;
            if (previous == current || diff >= 1 << (idLength - 1))
                throw new MalformedFileException("An AV1 frame has an invalid current_frame_id.");
        }

        for (int i = 0; i < FrameHeader.RefFrames; i++)
        {
            int slotId = state.Slots[i]?.FrameId ?? 0;
            bool stale =
                current - (1 << diffLength) > 0
                    ? slotId > current || slotId < current - (1 << diffLength)
                    : slotId > current && slotId < (1 << idLength) + current - (1 << diffLength);
            if (stale)
                state.ValidForReferencing[i] = false;
        }
    }

    private static void ReadBufferRemovalTimes(ref BitReader r, FrameHeader h, SequenceHeader s, int temporalId, int spatialId)
    {
        h.BufferRemovalTimePresent = r.ReadFlag();
        if (!h.BufferRemovalTimePresent)
            return;
        h.BufferRemovalTime = new uint[s.OperatingPoints.Length];
        for (int i = 0; i < s.OperatingPoints.Length; i++)
        {
            OperatingPoint op = s.OperatingPoints[i];
            if (op.DecoderModelPresent && BufferRemovalTimeCoded(op.Idc, temporalId, spatialId))
                h.BufferRemovalTime[i] = r.ReadUnsignedLiteral(s.BufferRemovalTimeLengthMinus1 + 1);
        }
    }

    // Whether buffer_removal_time is coded for an operating point that has a decoder model.
    internal static bool BufferRemovalTimeCoded(int idc, int temporalId, int spatialId) =>
        idc == 0 || (((idc >> temporalId) & 1) != 0 && ((idc >> (spatialId + 8)) & 1) != 0);

    // setup_frame_size: frame_size, superres_params (av1_calculate_scaled_superres_size) and render_size.
    private static void ReadFrameSize(ref BitReader r, FrameHeader h, SequenceHeader s)
    {
        int width;
        int height;
        if (h.FrameSizeOverrideFlag)
        {
            width = r.ReadLiteral(s.FrameWidthBits) + 1;
            height = r.ReadLiteral(s.FrameHeightBits) + 1;
            if (width > s.MaxFrameWidth || height > s.MaxFrameHeight)
                throw new MalformedFileException("AV1 frame dimensions are larger than the sequence's maximum.");
        }
        else
        {
            width = s.MaxFrameWidth;
            height = s.MaxFrameHeight;
        }

        SetFrameSize(ref r, h, s, width, height);
        h.RenderAndFrameSizeDifferent = r.ReadFlag();
        if (h.RenderAndFrameSizeDifferent)
        {
            h.RenderWidth = r.ReadLiteral(16) + 1;
            h.RenderHeight = r.ReadLiteral(16) + 1;
        }
        else
        {
            h.RenderWidth = h.UpscaledWidth;
            h.RenderHeight = h.FrameHeight;
        }
    }

    // superres_params and the sizes in units that follow from them.
    private static void SetFrameSize(ref BitReader r, FrameHeader h, SequenceHeader s, int width, int height)
    {
        h.UpscaledWidth = width;
        if (s.EnableSuperres)
        {
            h.UseSuperres = r.ReadFlag();
            if (h.UseSuperres)
            {
                h.SuperresDenom = r.ReadLiteral(3) + SuperresDenominatorMin;
                // The downscaled width stays at least 16, or the upscaled width when that is smaller.
                width = Math.Max(((width * SuperresNumerator) + (h.SuperresDenom / 2)) / h.SuperresDenom, Math.Min(16, width));
            }
        }

        h.FrameWidth = width;
        h.FrameHeight = height;
        h.MiCols = 2 * ((width + 7) >> 3);
        h.MiRows = 2 * ((height + 7) >> 3);
    }

    private static int TileLog2(int block, int target)
    {
        int k = 0;
        while ((block << k) < target)
            k++;
        return k;
    }

    // read_tile_info with av1_get_tile_limits, av1_calculate_tile_cols and _rows, and av1_is_min_tile_width_satisfied.
    private static void ReadTileInfo(ref BitReader r, FrameHeader h, SequenceHeader s)
    {
        TileInfo t = h.Tiles;
        int sbShift = s.Use128x128Superblock ? 5 : 4;
        int sbSizeLog2 = sbShift + 2;
        int sbCols = (h.MiCols + (1 << sbShift) - 1) >> sbShift;
        int sbRows = (h.MiRows + (1 << sbShift) - 1) >> sbShift;
        int maxTileWidthSb = MaxTileWidth >> sbSizeLog2;
        int maxTileAreaSb = MaxTileArea >> (2 * sbSizeLog2);
        t.MinLog2Cols = TileLog2(maxTileWidthSb, sbCols);
        t.MaxLog2Cols = TileLog2(1, Math.Min(sbCols, MaxTileCols));
        t.MaxLog2Rows = TileLog2(1, Math.Min(sbRows, MaxTileRows));
        int minLog2Tiles = Math.Max(t.MinLog2Cols, TileLog2(maxTileAreaSb, sbRows * sbCols));
        t.UniformSpacing = r.ReadFlag();
        int minInnerWidthMi;
        if (t.UniformSpacing)
        {
            t.ColsLog2 = t.MinLog2Cols;
            while (t.ColsLog2 < t.MaxLog2Cols && r.ReadFlag())
                t.ColsLog2++;
            int widthSb = (sbCols + (1 << t.ColsLog2) - 1) >> t.ColsLog2;
            t.MiColStarts = UniformStarts(sbCols, widthSb, sbShift, h.MiCols);
            minInnerWidthMi = Math.Min(widthSb << sbShift, h.MiCols);

            t.MinLog2Rows = Math.Max(minLog2Tiles - t.ColsLog2, 0);
            t.RowsLog2 = t.MinLog2Rows;
            while (t.RowsLog2 < t.MaxLog2Rows && r.ReadFlag())
                t.RowsLog2++;
            int heightSb = (sbRows + (1 << t.RowsLog2) - 1) >> t.RowsLog2;
            t.MiRowStarts = UniformStarts(sbRows, heightSb, sbShift, h.MiRows);
        }
        else
        {
            int widestSb = 1;
            int[] colStartsSb = ExplicitStarts(ref r, sbCols, maxTileWidthSb, MaxTileCols, ref widestSb);
            t.ColsLog2 = TileLog2(1, colStartsSb.Length - 1);
            minInnerWidthMi = int.MaxValue;
            for (int i = 0; i < colStartsSb.Length - 2; i++)
                minInnerWidthMi = Math.Min(minInnerWidthMi, (colStartsSb[i + 1] - colStartsSb[i]) << sbShift);

            int maxTileAreaInSb = sbRows * sbCols;
            if (minLog2Tiles > 0)
                maxTileAreaInSb >>= minLog2Tiles + 1;
            int maxTileHeightSb = Math.Max(maxTileAreaInSb / widestSb, 1);
            int unused = 1;
            int[] rowStartsSb = ExplicitStarts(ref r, sbRows, maxTileHeightSb, MaxTileRows, ref unused);
            t.RowsLog2 = TileLog2(1, rowStartsSb.Length - 1);
            t.MiColStarts = ToMi(colStartsSb, sbShift, h.MiCols);
            t.MiRowStarts = ToMi(rowStartsSb, sbShift, h.MiRows);
        }

        if (t.Cols > 1 && minInnerWidthMi << 2 < 64 << (h.UpscaledWidth != h.FrameWidth ? 1 : 0))
            throw new MalformedFileException("An AV1 frame's tiles do not satisfy the minimum tile width.");

        if (t.ColsLog2 > 0 || t.RowsLog2 > 0)
        {
            t.ContextUpdateTileId = r.ReadLiteral(t.RowsLog2 + t.ColsLog2);
            if (t.ContextUpdateTileId >= t.Count)
                throw new MalformedFileException("An AV1 frame has an invalid context_update_tile_id.");
            t.TileSizeBytes = r.ReadLiteral(2) + 1;
        }
    }

    private static int[] UniformStarts(int sbCount, int sizeSb, int sbShift, int miCount)
    {
        int tiles = (sbCount + sizeSb - 1) / sizeSb;
        var starts = new int[tiles + 1];
        for (int i = 0; i < tiles; i++)
            starts[i] = (i * sizeSb) << sbShift;
        starts[tiles] = miCount;
        return starts;
    }

    // The explicitly coded tile sizes of one direction, in superblocks; libaom stops at the 64th tile, whose end it
    // puts at the frame's edge.
    private static int[] ExplicitStarts(ref BitReader r, int sbCount, int maxSizeSb, int maxTiles, ref int widestSb)
    {
        var starts = new List<int>();
        int remaining = sbCount;
        int start = 0;
        while (remaining > 0 && starts.Count < maxTiles)
        {
            int size = 1 + r.ReadUniform(Math.Min(remaining, maxSizeSb));
            starts.Add(start);
            widestSb = Math.Max(widestSb, size);
            start += size;
            remaining -= size;
        }

        starts.Add(start + remaining);
        return [.. starts];
    }

    private static int[] ToMi(int[] startsSb, int sbShift, int miCount)
    {
        var starts = new int[startsSb.Length];
        for (int i = 0; i < startsSb.Length - 1; i++)
            starts[i] = startsSb[i] << sbShift;
        starts[^1] = miCount;
        return starts;
    }

    // setup_quantization.
    private static void ReadQuantization(ref BitReader r, FrameHeader h, SequenceHeader s)
    {
        h.BaseQIdx = r.ReadLiteral(8);
        h.DeltaQYDc = ReadDeltaQ(ref r, out h.DeltaQYDcCoded);
        if (s.NumPlanes > 1)
        {
            h.DiffUvDelta = s.SeparateUvDeltaQ && r.ReadFlag();
            h.DeltaQUDc = ReadDeltaQ(ref r, out h.DeltaQUDcCoded);
            h.DeltaQUAc = ReadDeltaQ(ref r, out h.DeltaQUAcCoded);
            if (h.DiffUvDelta)
            {
                h.DeltaQVDc = ReadDeltaQ(ref r, out h.DeltaQVDcCoded);
                h.DeltaQVAc = ReadDeltaQ(ref r, out h.DeltaQVAcCoded);
            }
            else
            {
                h.DeltaQVDc = h.DeltaQUDc;
                h.DeltaQVAc = h.DeltaQUAc;
            }
        }

        h.UsingQmatrix = r.ReadFlag();
        if (h.UsingQmatrix)
        {
            h.QmY = r.ReadLiteral(4);
            h.QmU = r.ReadLiteral(4);
            h.QmV = s.SeparateUvDeltaQ ? r.ReadLiteral(4) : h.QmU;
        }
    }

    private static int ReadDeltaQ(ref BitReader r, out bool coded)
    {
        coded = r.ReadFlag();
        return coded ? r.ReadSigned(7) : 0;
    }

    // setup_segmentation, with av1_calculate_segdata.
    private static void ReadSegmentation(ref BitReader r, FrameHeader h, FrameHeader? primary)
    {
        h.SegmentationEnabled = r.ReadFlag();
        if (!h.SegmentationEnabled)
            return;
        h.SegmentationUpdateMap = true;
        if (primary is not null)
        {
            h.SegmentationUpdateMap = r.ReadFlag();
            h.SegmentationTemporalUpdate = h.SegmentationUpdateMap && r.ReadFlag();
            if (!r.ReadFlag())
            {
                h.FeatureValue = primary.FeatureValue;
                h.FeatureEnabled = primary.FeatureEnabled;
                h.FeatureData = primary.FeatureData;
                h.LastActiveSegId = primary.LastActiveSegId;
                h.SegIdPreSkip = primary.SegIdPreSkip;
                return;
            }
        }

        for (int i = 0; i < FrameHeader.MaxSegments; i++)
        {
            for (int j = 0; j < FrameHeader.SegmentFeatures; j++)
            {
                if (!r.ReadFlag())
                    continue;
                h.FeatureEnabled[i, j] = true;
                int max = s_featureMax[j];
                int value = s_featureSigned[j] ? r.ReadSigned(s_featureBits[j] + 1) : r.ReadLiteral(s_featureBits[j]);
                h.FeatureValue[(i * FrameHeader.SegmentFeatures) + j] = value;
                h.FeatureData[i, j] = Math.Clamp(value, s_featureSigned[j] ? -max : 0, max);
                h.LastActiveSegId = i;
                if (j >= SegLevelRefFrame)
                    h.SegIdPreSkip = true;
            }
        }
    }

    // The segment's quantizer index, av1_get_qindex: ALT_Q added to base_q_idx when enabled.
    internal static int SegmentQIndex(FrameHeader h, int segment) =>
        h.SegmentationEnabled && h.FeatureEnabled[segment, 0]
            ? Math.Clamp(h.BaseQIdx + h.FeatureData[segment, 0], 0, 255)
            : h.BaseQIdx;

    private static void SetLossless(FrameHeader h)
    {
        bool deltasZero = h.DeltaQYDc == 0 && h.DeltaQUDc == 0 && h.DeltaQUAc == 0 && h.DeltaQVDc == 0 && h.DeltaQVAc == 0;
        bool all = true;
        for (int segment = 0; segment < FrameHeader.MaxSegments; segment++)
        {
            h.Lossless[segment] = SegmentQIndex(h, segment) == 0 && deltasZero;
            all &= h.Lossless[segment];
        }

        h.CodedLossless = all;
        h.AllLossless = all && h.FrameWidth == h.UpscaledWidth;
    }

    // setup_loopfilter: the deltas start from those of the primary reference frame, or their defaults.
    private static void ReadLoopFilter(ref BitReader r, FrameHeader h, SequenceHeader s, FrameHeader? primary)
    {
        if (h.CodedLossless || h.AllowIntrabc)
            return;
        if (primary is not null)
        {
            primary.LoopFilterRefDeltas.CopyTo(h.LoopFilterRefDeltas, 0);
            primary.LoopFilterModeDeltas.CopyTo(h.LoopFilterModeDeltas, 0);
        }

        h.LoopFilterLevel[0] = r.ReadLiteral(6);
        h.LoopFilterLevel[1] = r.ReadLiteral(6);
        if (s.NumPlanes > 1 && (h.LoopFilterLevel[0] != 0 || h.LoopFilterLevel[1] != 0))
        {
            h.LoopFilterLevel[2] = r.ReadLiteral(6);
            h.LoopFilterLevel[3] = r.ReadLiteral(6);
        }

        h.LoopFilterSharpness = r.ReadLiteral(3);
        h.LoopFilterDeltaEnabled = r.ReadFlag();
        if (!h.LoopFilterDeltaEnabled)
            return;
        h.LoopFilterDeltaUpdate = r.ReadFlag();
        if (!h.LoopFilterDeltaUpdate)
            return;
        for (int i = 0; i < FrameHeader.RefFrames; i++)
        {
            h.UpdateRefDelta[i] = r.ReadFlag();
            if (h.UpdateRefDelta[i])
                h.LoopFilterRefDeltas[i] = r.ReadSigned(7);
        }

        for (int i = 0; i < 2; i++)
        {
            h.UpdateModeDelta[i] = r.ReadFlag();
            if (h.UpdateModeDelta[i])
                h.LoopFilterModeDeltas[i] = r.ReadSigned(7);
        }
    }

    // setup_cdef: strengths as coded (a secondary strength of 3 means 4).
    private static void ReadCdef(ref BitReader r, FrameHeader h, SequenceHeader s)
    {
        if (h.CodedLossless || h.AllowIntrabc || !s.EnableCdef)
            return;
        h.CdefDamping = r.ReadLiteral(2) + 3;
        h.CdefBits = r.ReadLiteral(2);
        for (int i = 0; i < 1 << h.CdefBits; i++)
        {
            h.CdefYPriStrength[i] = r.ReadLiteral(4);
            h.CdefYSecStrength[i] = r.ReadLiteral(2);
            if (s.NumPlanes > 1)
            {
                h.CdefUvPriStrength[i] = r.ReadLiteral(4);
                h.CdefUvSecStrength[i] = r.ReadLiteral(2);
            }
        }
    }

    // decode_restoration_mode; unit sizes stay RESTORATION_UNITSIZE_MAX (256) when no plane restores.
    private static void ReadRestoration(ref BitReader r, FrameHeader h, SequenceHeader s)
    {
        Array.Fill(h.LoopRestorationSize, 256);
        if (h.AllLossless || h.AllowIntrabc || !s.EnableRestoration)
            return;
        bool chromaUses = false;
        for (int plane = 0; plane < s.NumPlanes; plane++)
        {
            h.LrType[plane] = r.ReadLiteral(2);
            h.FrameRestorationType[plane] = s_remapLrType[h.LrType[plane]];
            if (h.FrameRestorationType[plane] != RestorationType.None)
            {
                h.UsesLr = true;
                chromaUses |= plane > 0;
            }
        }

        if (!h.UsesLr)
            return;
        int shift;
        if (s.Use128x128Superblock)
        {
            h.LrUnitShift = r.ReadBit();
            shift = h.LrUnitShift + 1;
        }
        else
        {
            h.LrUnitShift = r.ReadBit();
            shift = h.LrUnitShift;
            if (shift != 0)
            {
                h.LrUnitExtraShift = r.ReadBit();
                shift += h.LrUnitExtraShift;
            }
        }

        if (s.SubsamplingX != 0 && s.SubsamplingY != 0 && chromaUses)
            h.LrUvShift = r.ReadBit();
        int size = 256 >> (2 - shift);
        h.LoopRestorationSize[0] = size;
        h.LoopRestorationSize[1] = size >> h.LrUvShift;
        h.LoopRestorationSize[2] = size >> h.LrUvShift;
    }

    // read_film_grain_params.
    private static FilmGrainParams ReadFilmGrain(ref BitReader r, FrameHeader h, SequenceHeader s, FrameHeaderState state)
    {
        var g = new FilmGrainParams { ApplyGrain = r.ReadFlag() };
        if (!g.ApplyGrain)
            return g;
        g.GrainSeed = r.ReadLiteral(16);
        g.UpdateGrain = h.FrameType != FrameType.Inter || r.ReadFlag();
        if (!g.UpdateGrain)
        {
            int slot = r.ReadLiteral(3);
            FilmGrainParams? inherited = h.RefFrameIdx.Contains(slot) ? state.Slots[slot]?.FilmGrain : null;
            return inherited?.WithSeed(g.GrainSeed)
                ?? throw new MalformedFileException("An AV1 frame takes its film grain from a frame that has none.");
        }

        g.PointsY = ReadScalingPoints(ref r, 14, "luma");
        g.ChromaScalingFromLuma = !s.MonoChrome && r.ReadFlag();
        if (!(s.MonoChrome || g.ChromaScalingFromLuma || (s.SubsamplingX == 1 && s.SubsamplingY == 1 && g.PointsY.Length == 0)))
        {
            g.PointsCb = ReadScalingPoints(ref r, 10, "cb");
            g.PointsCr = ReadScalingPoints(ref r, 10, "cr");
            if (s.SubsamplingX == 1 && s.SubsamplingY == 1 && (g.PointsCb.Length == 0) != (g.PointsCr.Length == 0))
                throw new UnsupportedFormatException("In AV1 4:2:0, film grain applies to both chroma components or neither.");
        }

        g.ScalingShift = r.ReadLiteral(2) + 8;
        g.ArCoeffLag = r.ReadLiteral(2);
        int positionsLuma = 2 * g.ArCoeffLag * (g.ArCoeffLag + 1);
        int positionsChroma = positionsLuma + (g.PointsY.Length > 0 ? 1 : 0);
        if (g.PointsY.Length > 0)
            g.ArCoeffsY = ReadArCoefficients(ref r, positionsLuma);
        if (g.PointsCb.Length > 0 || g.ChromaScalingFromLuma)
            g.ArCoeffsCb = ReadArCoefficients(ref r, positionsChroma);
        if (g.PointsCr.Length > 0 || g.ChromaScalingFromLuma)
            g.ArCoeffsCr = ReadArCoefficients(ref r, positionsChroma);
        g.ArCoeffShift = r.ReadLiteral(2) + 6;
        g.GrainScaleShift = r.ReadLiteral(2);
        if (g.PointsCb.Length > 0)
        {
            g.CbMult = r.ReadLiteral(8);
            g.CbLumaMult = r.ReadLiteral(8);
            g.CbOffset = r.ReadLiteral(9);
        }

        if (g.PointsCr.Length > 0)
        {
            g.CrMult = r.ReadLiteral(8);
            g.CrLumaMult = r.ReadLiteral(8);
            g.CrOffset = r.ReadLiteral(9);
        }

        g.OverlapFlag = r.ReadFlag();
        g.ClipToRestrictedRange = r.ReadFlag();
        return g;
    }

    private static (int Value, int Scaling)[] ReadScalingPoints(ref BitReader r, int max, string component)
    {
        int count = r.ReadLiteral(4);
        if (count > max)
            throw new UnsupportedFormatException($"The AV1 film grain {component} scaling function has more than {max} points.");
        var points = new (int Value, int Scaling)[count];
        for (int i = 0; i < count; i++)
        {
            int value = r.ReadLiteral(8);
            if (i > 0 && points[i - 1].Value >= value)
                throw new UnsupportedFormatException("The AV1 film grain scaling points' first coordinates must increase.");
            points[i] = (value, r.ReadLiteral(8));
        }

        return points;
    }

    private static int[] ReadArCoefficients(ref BitReader r, int count)
    {
        var coefficients = new int[count];
        for (int i = 0; i < count; i++)
            coefficients[i] = r.ReadLiteral(8) - 128;
        return coefficients;
    }
}
