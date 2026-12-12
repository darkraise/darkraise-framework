// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/bitstream.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Filters;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;

// The OBU_FRAME of a shown key frame (write_uncompressed_header_obu and the single tile group): no superres, no
// screen content tools, CDF adaptation on and no frame-end update, no segmentation or delta q, the given loop filter
// levels with the default deltas, the given CDEF parameters (none where the sequence header turns CDEF off),
// restoration off by the sequence header, TX_MODE_SELECT and the full transform set.
internal static class FrameHeaderWriter
{
    private const int OrderHintBits = 7;
    private const int MaxTileWidth = 4096;
    private const int MaxTileArea = 4096 * 2304;
    private const int MaxTileRows = 64;
    private const int MaxTileCols = 64;

    internal static byte[] WriteFrameObu(
        Av1EncodeSettings settings,
        SizeI size,
        int baseQIndex,
        in LoopFilterLevels loopFilter,
        CdefParams? cdef,
        ReadOnlySpan<byte> tileData
    )
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (baseQIndex is < 0 or > 255)
            throw new ArgumentOutOfRangeException(nameof(baseQIndex), baseQIndex, "A key frame has a base_q_idx of 0 to 255.");

        // base_q_idx 0 with no delta makes the frame CodedLossless: no delta_q_present, no loop filter parameters and
        // TxMode ONLY_4X4 without a tx_mode_select bit.
        bool lossless = baseQIndex == 0;
        bool reduced = settings.StillPicture;
        int miCols = MiUnits(size.Width);
        int miRows = MiUnits(size.Height);

        var w = new BitWriter();
        if (!reduced)
        {
            w.WriteBit(false); // show_existing_frame
            w.WriteLiteral(0, 2); // frame_type: KEY_FRAME
            w.WriteBit(true); // show_frame
        }

        w.WriteBit(false); // disable_cdf_update
        w.WriteBit(false); // allow_screen_content_tools (seq_force_screen_content_tools is SELECT)
        if (!reduced)
        {
            w.WriteBit(false); // frame_size_override_flag
            w.WriteLiteral(0, OrderHintBits); // order_hint
        }

        w.WriteBit(false); // render_and_frame_size_different
        if (!reduced)
            w.WriteBit(true); // disable_frame_end_update_cdf

        WriteTileInfo(w, miCols, miRows);

        w.WriteLiteral(baseQIndex, 8);
        w.WriteBit(false); // DeltaQYDc delta_coded
        if (settings.Layout != Av1ChromaLayout.Mono)
        {
            w.WriteBit(false); // DeltaQUDc delta_coded (separate_uv_delta_q is 0)
            w.WriteBit(false); // DeltaQUAc delta_coded
        }

        w.WriteBit(false); // using_qmatrix
        w.WriteBit(false); // segmentation_enabled
        if (!lossless)
        {
            w.WriteBit(false); // delta_q_present
            w.WriteLiteral(loopFilter.Luma0, 6); // loop_filter_level[0]
            w.WriteLiteral(loopFilter.Luma1, 6); // loop_filter_level[1]
            if (settings.Layout != Av1ChromaLayout.Mono && loopFilter.FiltersLuma)
            {
                w.WriteLiteral(loopFilter.U, 6); // loop_filter_level[2]
                w.WriteLiteral(loopFilter.V, 6); // loop_filter_level[3]
            }

            w.WriteLiteral(loopFilter.Sharpness, 3); // loop_filter_sharpness
            w.WriteBit(true); // loop_filter_delta_enabled
            w.WriteBit(false); // loop_filter_delta_update: the default deltas
            if (cdef is not null)
                WriteCdef(w, cdef, settings.Layout != Av1ChromaLayout.Mono);
            w.WriteBit(true); // tx_mode_select: TX_MODE_SELECT
        }

        w.WriteBit(false); // reduced_tx_set

        // byte_alignment, then the tile group of one tile, whose data carries no size.
        byte[] header = w.ToArray();
        var payload = new byte[header.Length + tileData.Length];
        header.CopyTo(payload, 0);
        tileData.CopyTo(payload.AsSpan(header.Length));
        return ObuWriter.Write(ObuType.Frame, payload);
    }

    // encode_cdef: cdef_damping_minus_3, cdef_bits and each strength (primary * 4 + secondary) for luma and chroma.
    private static void WriteCdef(BitWriter w, CdefParams cdef, bool chroma)
    {
        w.WriteLiteral(cdef.Damping - 3, 2);
        w.WriteLiteral(cdef.Bits, 2);
        for (int i = 0; i < 1 << cdef.Bits; i++)
        {
            w.WriteLiteral(cdef.Strengths[i], 6);
            if (chroma)
                w.WriteLiteral(cdef.UvStrengths[i], 6);
        }
    }

    // MiCols and MiRows: the frame in 4x4 units, rounded up to 8x8.
    internal static int MiUnits(int pixels) => 2 * ((pixels + 7) >> 3);

    // tile_info with uniform spacing at the fewest tiles; a frame that needs more than one tile is refused.
    private static void WriteTileInfo(BitWriter w, int miCols, int miRows)
    {
        int sbCols = (miCols + 15) >> 4;
        int sbRows = (miRows + 15) >> 4;
        const int sbShift = 4;
        int maxTileWidthSb = MaxTileWidth >> (sbShift + 2);
        int maxTileAreaSb = MaxTileArea >> (2 * (sbShift + 2));
        int minLog2TileCols = TileLog2(maxTileWidthSb, sbCols);
        int maxLog2TileCols = TileLog2(1, Math.Min(sbCols, MaxTileCols));
        int maxLog2TileRows = TileLog2(1, Math.Min(sbRows, MaxTileRows));
        int minLog2Tiles = Math.Max(minLog2TileCols, TileLog2(maxTileAreaSb, sbRows * sbCols));
        int tileColsLog2 = minLog2TileCols;
        int tileRowsLog2 = Math.Max(minLog2Tiles - tileColsLog2, 0);
        if (tileColsLog2 > 0 || tileRowsLog2 > 0)
            throw new NotSupportedException("The AV1 encoder does not write frames of more than one tile yet.");

        w.WriteBit(true); // uniform_tile_spacing_flag
        if (tileColsLog2 < maxLog2TileCols)
            w.WriteBit(false); // increment_tile_cols_log2
        if (tileRowsLog2 < maxLog2TileRows)
            w.WriteBit(false); // increment_tile_rows_log2
    }

    private static int TileLog2(int blockSize, int target)
    {
        int k = 0;
        while ((blockSize << k) < target)
            k++;
        return k;
    }
}
