// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/bitstream.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Filters;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;

// The tile layout of a frame: uniform spacing at the fewest tiles AV1's 4096-pixel tile width and 4096x2304 tile area
// allow (av1_get_tile_limits, uniform_tile_spacing_flag 1 with no increments). Starts hold one more entry than there
// are tiles: the frame's end in 4x4 units.
internal sealed record TileLayout(
    int ColsLog2,
    int RowsLog2,
    int MaxColsLog2,
    int MaxRowsLog2,
    int[] MiColStarts,
    int[] MiRowStarts
)
{
    internal int MinColsLog2 { get; init; }

    internal int Cols => MiColStarts.Length - 1;
    internal int Rows => MiRowStarts.Length - 1;
    internal int Count => Cols * Rows;
}

// The OBU_FRAME of a shown key frame (write_uncompressed_header_obu and one tile group of every tile): no superres, no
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
        IReadOnlyList<byte[]> tiles
    )
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(tiles);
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

        TileLayout layout = Tiles(miCols, miRows);
        if (tiles.Count != layout.Count)
            throw new ArgumentException($"The frame has {layout.Count} tiles, not {tiles.Count}.", nameof(tiles));
        int tileSizeBytes = TileSizeBytes(tiles);
        WriteTileInfo(w, layout, tileSizeBytes);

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
        return WriteFrameObu(w.ToArray(), tiles, tileSizeBytes);
    }

    // OBU_FRAME of a frame header and one tile group of every tile.
    internal static byte[] WriteFrameObu(byte[] header, IReadOnlyList<byte[]> tiles, int tileSizeBytes)
    {
        // byte_alignment, then the tile group: with more than one tile, tile_start_and_end_present_flag 0 and its
        // byte_alignment, and every tile but the last after its tile_size_minus_1 in TileSizeBytes little-endian bytes.
        long length = header.Length + (tiles.Count > 1 ? 1 : 0);
        for (int i = 0; i < tiles.Count; i++)
            length += tiles[i].Length + (i < tiles.Count - 1 ? tileSizeBytes : 0);
        var payload = new byte[checked((int)length)];
        header.CopyTo(payload, 0);
        int offset = header.Length + (tiles.Count > 1 ? 1 : 0);
        for (int i = 0; i < tiles.Count; i++)
        {
            if (i < tiles.Count - 1)
            {
                uint sizeMinus1 = (uint)tiles[i].Length - 1;
                for (int b = 0; b < tileSizeBytes; b++)
                    payload[offset++] = (byte)(sizeMinus1 >> (8 * b));
            }

            tiles[i].CopyTo(payload, offset);
            offset += tiles[i].Length;
        }

        return ObuWriter.Write(ObuType.Frame, payload);
    }

    // The fewest bytes that hold every tile's size minus 1 but the last's (1 where there is one tile).
    internal static int TileSizeBytes(IReadOnlyList<byte[]> tiles)
    {
        long largest = 0;
        for (int i = 0; i < tiles.Count - 1; i++)
            largest = Math.Max(largest, tiles[i].Length - 1L);
        int bytes = 1;
        while (bytes < 4 && largest >> (8 * bytes) != 0)
            bytes++;
        return bytes;
    }

    // encode_cdef: cdef_damping_minus_3, cdef_bits and each strength (primary * 4 + secondary) for luma and chroma.
    internal static void WriteCdef(BitWriter w, CdefParams cdef, bool chroma)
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

    // tile_info's uniform branch: the column and row log2 at their minimums, each tile's start in 4x4 units.
    internal static TileLayout Tiles(int miCols, int miRows, int leastColsLog2 = 0)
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
        int colsLog2 = Math.Clamp(leastColsLog2, minLog2TileCols, Math.Max(minLog2TileCols, maxLog2TileCols));
        int rowsLog2 = Math.Max(minLog2Tiles - colsLog2, 0);
        return new TileLayout(
            colsLog2,
            rowsLog2,
            maxLog2TileCols,
            maxLog2TileRows,
            Starts(sbCols, colsLog2, miCols),
            Starts(sbRows, rowsLog2, miRows)
        )
        {
            MinColsLog2 = minLog2TileCols,
        };
    }

    private static int[] Starts(int sbs, int log2, int miEnd)
    {
        int tileSb = (sbs + (1 << log2) - 1) >> log2;
        var starts = new List<int>();
        for (int start = 0; start < sbs; start += tileSb)
            starts.Add(start << 4);
        starts.Add(miEnd);
        return [.. starts];
    }

    internal static void WriteTileInfo(BitWriter w, TileLayout layout, int tileSizeBytes)
    {
        w.WriteBit(true); // uniform_tile_spacing_flag
        for (int i = layout.MinColsLog2; i < layout.ColsLog2; i++)
            w.WriteBit(true); // increment_tile_cols_log2
        if (layout.ColsLog2 < layout.MaxColsLog2)
            w.WriteBit(false); // increment_tile_cols_log2
        if (layout.RowsLog2 < layout.MaxRowsLog2)
            w.WriteBit(false); // increment_tile_rows_log2
        if (layout.ColsLog2 > 0 || layout.RowsLog2 > 0)
        {
            w.WriteLiteral(0, layout.ColsLog2 + layout.RowsLog2); // context_update_tile_id
            w.WriteLiteral(tileSizeBytes - 1, 2); // tile_size_bytes_minus_1
        }
    }

    private static int TileLog2(int blockSize, int target)
    {
        int k = 0;
        while ((blockSize << k) < target)
            k++;
        return k;
    }
}
