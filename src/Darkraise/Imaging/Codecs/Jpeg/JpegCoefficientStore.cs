// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdcoefct.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>
/// The coefficients of a decode, with each component's quantization table latched for the IDCT. In single-MCU-row mode
/// (a single-scan decode, <c>jdcoefct.c</c>'s single-pass buffer) the store holds one MCU row: when a scan decoder asks
/// for a block of a later row, the current row is complete, is handed to the row callback and is cleared for the next.
/// In whole-image mode (a multi-scan decode, the pre-zeroed <c>whole_image</c> arrays) it holds every MCU row, the scans
/// add to it in any order, and <see cref="Finish"/> hands every row to the callback in turn, with libjpeg's block
/// smoothing (<c>smoothing_ok</c>, <c>decompress_smooth_data</c>) applied to a progressive decode whose low AC
/// coefficients are not all known to full precision. A row holds every block an MCU row covers, padding blocks past a
/// component's edge included.
/// </summary>
internal sealed class JpegCoefficientStore : IJpegCoefficientSink
{
    private readonly JpegFrame _frame;
    private readonly Action<int> _rowComplete;
    private readonly bool _wholeImage;

    // [component][slot]: one slot per MCU row in whole-image mode, one slot in single-MCU-row mode.
    private readonly short[][][] _rows;
    private readonly int[] _blocksPerLine;
    private readonly int[] _verticalFactors;
    private readonly short[][] _multipliers;
    private readonly bool[] _latched;
    private readonly ushort[][] _quantValues;

    // cinfo->coef_bits[ci] and coef_bits[ci + num_components], by zigzag position: the Al of the last scan that coded
    // the coefficient (-1 before any), and the value before the scan that coded it last.
    private readonly int[][] _coefBits;
    private readonly int[][] _prevCoefBits;
    private int _scans;

    // smoothing_ok's coef_bits_latch for zigzag positions 0 to 9: the progression at the output pass, and before the last
    // scan; and one MCU row of smoothed blocks per component, which StoredBlock returns while smoothing.
    private int[][]? _bitsLatch;
    private int[][]? _prevBitsLatch;
    private short[][]? _smoothed;
    private int _row;

    // The MCU row of the block asked for last; the next one is mostly in the same.
    private int _lastMcuRow;

    /// <summary>Creates a single-MCU-row store for <paramref name="frame"/>, latching each component's quantization table.</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="quantTables">The quantization tables in natural order, by slot; each component's table must be present.</param>
    /// <param name="rowComplete">Called with each MCU row's index once its coefficients are complete.</param>
    public JpegCoefficientStore(JpegFrame frame, ushort[]?[] quantTables, Action<int> rowComplete)
        : this(frame, rowComplete, wholeImage: false)
    {
        ArgumentNullException.ThrowIfNull(quantTables);
        for (int i = 0; i < frame.Components.Length; i++)
            LatchComponent(i, quantTables);
    }

    private JpegCoefficientStore(JpegFrame frame, Action<int> rowComplete, bool wholeImage)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(rowComplete);
        _frame = frame;
        _rowComplete = rowComplete;
        _wholeImage = wholeImage;
        int count = frame.Components.Length;
        int slots = wholeImage ? frame.McuRows : 1;
        _rows = new short[count][][];
        _blocksPerLine = new int[count];
        _verticalFactors = new int[count];
        _multipliers = new short[count][];
        _latched = new bool[count];
        _quantValues = new ushort[count][];
        _coefBits = new int[count][];
        _prevCoefBits = new int[count][];
        for (int i = 0; i < count; i++)
        {
            _quantValues[i] = new ushort[64];
            _coefBits[i] = new int[64];
            Array.Fill(_coefBits[i], -1);
            _prevCoefBits[i] = new int[64];
            JpegComponent component = frame.Components[i];
            _blocksPerLine[i] = BlocksPerLine(frame, component);
            _verticalFactors[i] = component.V;
            _multipliers[i] = new short[64];
            _rows[i] = new short[slots][];
            for (int slot = 0; slot < slots; slot++)
                _rows[i][slot] = AllocationHook.Allocate<short>((long)_blocksPerLine[i] * component.V * 64);
        }
    }

    /// <summary>
    /// Creates a whole-image store after checking its size, every component's MCU rows at 64 coefficients of 2 bytes a
    /// block, against <see cref="DecodeLimits.MaxDecompressedBytes"/>. No table is latched until <see cref="BeginScan"/>.
    /// </summary>
    /// <exception cref="LimitExceededException">The store would pass the limit.</exception>
    public static JpegCoefficientStore WholeImage(JpegFrame frame, DecodeLimits limits, Action<int> rowComplete)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(limits);
        long bytes = 0;
        foreach (JpegComponent component in frame.Components)
            bytes += (long)BlocksPerLine(frame, component) * frame.McuRows * component.V * 64 * sizeof(short);
        if (bytes > limits.MaxDecompressedBytes)
            throw new LimitExceededException(
                $"The JPEG's coefficient store needs {bytes} bytes; the limit is {limits.MaxDecompressedBytes}."
            );
        return new JpegCoefficientStore(frame, rowComplete, wholeImage: true);
    }

    /// <summary>
    /// The last MCU row the last scan decoded before its data ran out (<c>last_good_iMCU_row</c>); block smoothing reads
    /// the progression before that scan for later rows. Every row is good until it is set.
    /// </summary>
    public int LastGoodMcuRow { get; set; } = int.MaxValue;

    /// <summary>The MCU row the store holds, or the one the output pass is at.</summary>
    public int CurrentMcuRow => _row;

    /// <summary>
    /// Starts <paramref name="scan"/>: latches the quantization table of each of its components that has none yet, as
    /// libjpeg's <c>latch_quant_tables</c> does when a component's first scan starts (a later DQT does not change it),
    /// and in a progressive frame records the scan's progression as <c>jdphuff.c</c>'s <c>start_pass_phuff_decoder</c>
    /// updates <c>coef_bits</c>.
    /// </summary>
    /// <returns>
    /// False when the progression is inconsistent with the scans before it, which libjpeg only warns about
    /// (<c>JWRN_BOGUS_PROGRESSION</c>): an AC scan before any DC scan of its component, or a successive approximation
    /// step that does not continue from the last scan of a coefficient.
    /// </returns>
    /// <exception cref="ArgumentException">A component's table is missing.</exception>
    public bool BeginScan(JpegScan scan, ushort[]?[] quantTables)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(quantTables);
        _scans++;
        bool consistent = true;
        foreach (JpegComponent component in scan.Components)
        {
            if (!_latched[component.Index])
                LatchComponent(component.Index, quantTables);
            if (!_frame.Progressive)
                continue;
            int[] bits = _coefBits[component.Index];
            int[] previous = _prevCoefBits[component.Index];
            if (scan.Ss != 0 && bits[0] < 0)
                consistent = false;
            for (int k = Math.Min(scan.Ss, 1); k <= Math.Max(scan.Se, 9); k++)
                previous[k] = _scans > 1 ? bits[k] : 0;
            for (int k = scan.Ss; k <= scan.Se; k++)
            {
                if (scan.Ah != Math.Max(bits[k], 0))
                    consistent = false;
                bits[k] = scan.Al;
            }
        }
        return consistent;
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">In single-MCU-row mode, the block belongs to an MCU row before the current one.</exception>
    public Span<short> Block(int component, int blockRow, int blockColumn)
    {
        int v = _verticalFactors[component];
        int mcuRow = _lastMcuRow;
        int within = blockRow - (mcuRow * v);
        if ((uint)within >= (uint)v)
        {
            mcuRow = blockRow / v;
            within = blockRow - (mcuRow * v);
            _lastMcuRow = mcuRow;
        }
        if (_wholeImage)
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)mcuRow, (uint)_frame.McuRows, nameof(blockRow));
        else if (mcuRow != _row)
            AdvanceTo(mcuRow);
        return At(component, mcuRow, within, blockColumn);
    }

    /// <summary>
    /// Single-MCU-row mode: completes the current MCU row and every later one, those with no data left zero. Whole-image
    /// mode: hands every MCU row to the row callback in order.
    /// </summary>
    public void Finish()
    {
        if (_wholeImage && _row == 0 && SmoothingOk())
        {
            _smoothed = new short[_frame.Components.Length][];
            for (int i = 0; i < _smoothed.Length; i++)
                _smoothed[i] = new short[_rows[i][0].Length];
        }
        while (_row < _frame.McuRows)
            CompleteRow();
    }

    /// <summary>The 64 coefficients of a block of the current MCU row, in natural order.</summary>
    /// <param name="component">The component's index in the frame.</param>
    /// <param name="blockRow">The block row, from the top of the image; it must lie in the current MCU row.</param>
    /// <param name="blockColumn">The block column.</param>
    public ReadOnlySpan<short> StoredBlock(int component, int blockRow, int blockColumn)
    {
        int v = _frame.Components[component].V;
        int within = blockRow - (_row * v);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)within, (uint)v, nameof(blockRow));
        if (_smoothed is not null)
            return _smoothed[component].AsSpan(((within * _blocksPerLine[component]) + blockColumn) * 64, 64);
        return At(component, _row, within, blockColumn);
    }

    /// <summary>The IDCT multipliers of a component: its latched quantization table in natural order, zero when none is.</summary>
    public ReadOnlySpan<short> Multipliers(int component) => _multipliers[component];

    // The coefficient arrays span max(MCUs per line x H, the component's own blocks) columns: interleaved scans reach
    // the padding blocks of the last MCU column, and a non-interleaved scan reaches only the component's blocks.
    private static int BlocksPerLine(JpegFrame frame, JpegComponent component) =>
        Math.Max(frame.McusPerLine * component.H, component.BlocksPerLine);

    private Span<short> At(int component, int mcuRow, int rowInMcu, int blockColumn)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(
            (uint)blockColumn,
            (uint)_blocksPerLine[component],
            nameof(blockColumn)
        );
        short[] row = _rows[component][_wholeImage ? mcuRow : 0];
        return row.AsSpan(((rowInMcu * _blocksPerLine[component]) + blockColumn) * 64, 64);
    }

    private void LatchComponent(int component, ushort[]?[] quantTables)
    {
        int slot = _frame.Components[component].QuantTable;
        ushort[] table =
            quantTables[slot] ?? throw new ArgumentException($"Quantization table {slot} is missing.", nameof(quantTables));
        // ISLOW_MULT_TYPE is a 16-bit short at 8 bits: a 16-bit table value over 32767 wraps, as in libjpeg.
        for (int k = 0; k < 64; k++)
            _multipliers[component][k] = unchecked((short)table[k]);
        table.AsSpan(0, 64).CopyTo(_quantValues[component]);
        _latched[component] = true;
    }

    private void AdvanceTo(int mcuRow)
    {
        if (mcuRow < _row || mcuRow >= _frame.McuRows)
            throw new InvalidOperationException($"MCU row {mcuRow} was asked for while row {_row} is current.");
        while (_row < mcuRow)
            CompleteRow();
    }

    private void CompleteRow()
    {
        if (_smoothed is not null)
            SmoothRow(_row);
        _rowComplete(_row);
        if (!_wholeImage)
            foreach (short[][] slots in _rows)
                Array.Clear(slots[0]);
        _row++;
    }

    // smoothing_ok: every component latched, its DC and first 9 AC quantizers nonzero and its DC at least partly known;
    // useful when some of the first 9 AC coefficients is not known to full precision. Latches the progression.
    private bool SmoothingOk()
    {
        if (!_frame.Progressive)
            return false;
        int count = _frame.Components.Length;
        _bitsLatch = new int[count][];
        _prevBitsLatch = new int[count][];
        bool useful = false;
        for (int i = 0; i < count; i++)
        {
            if (!_latched[i])
                return false;
            ushort[] q = _quantValues[i];
            if (q[0] == 0 || q[Q01] == 0 || q[Q10] == 0 || q[Q20] == 0 || q[Q11] == 0)
                return false;
            if (q[Q02] == 0 || q[Q03] == 0 || q[Q12] == 0 || q[Q21] == 0 || q[Q30] == 0)
                return false;
            int[] bits = _coefBits[i];
            if (bits[0] < 0)
                return false;
            int[] latch = _bitsLatch[i] = new int[SavedCoefficients];
            int[] previous = _prevBitsLatch[i] = new int[SavedCoefficients];
            latch[0] = bits[0];
            for (int k = 1; k < SavedCoefficients; k++)
            {
                previous[k] = _scans > 1 ? _prevCoefBits[i][k] : -1;
                latch[k] = bits[k];
                if (bits[k] != 0)
                    useful = true;
            }
        }
        return useful;
    }

    // Natural-order positions of zigzag coefficients 1 to 9, and how many coefficients coef_bits_latch keeps.
    private const int Q01 = 1;
    private const int Q10 = 8;
    private const int Q20 = 16;
    private const int Q11 = 9;
    private const int Q02 = 2;
    private const int Q03 = 3;
    private const int Q12 = 10;
    private const int Q21 = 17;
    private const int Q30 = 24;
    private const int SavedCoefficients = 10;

    // decompress_smooth_data for one MCU row: each block of the component's own block area is copied and its first AC
    // coefficients estimated from the DCs of the 5x5 blocks around it (and, with no AC data at all, its DC too) where
    // they are still zero and not known to full precision. Neighbours come from the unsmoothed store; the row indices
    // follow libjpeg's, which count the last MCU row's real block rows as that row's height.
    private void SmoothRow(int mcuRow)
    {
        int lastMcuRow = _frame.McuRows - 1;
        int[] dc = new int[25];
        Span<int> rows = stackalloc int[5];
        for (int ci = 0; ci < _frame.Components.Length; ci++)
        {
            JpegComponent component = _frame.Components[ci];
            int v = component.V;
            short[] output = _smoothed![ci];
            _rows[ci][mcuRow].CopyTo(output, 0);
            int blockRows = mcuRow < lastMcuRow ? v : component.BlockRows % v;
            if (blockRows == 0)
                blockRows = v;

            int[] bits = mcuRow > LastGoodMcuRow ? _prevBitsLatch![ci] : _bitsLatch![ci];
            bool changeDc = true;
            for (int k = 1; k < SavedCoefficients; k++)
                changeDc &= bits[k] == -1;
            ushort[] q = _quantValues[ci];
            long q00 = q[0];

            int imageBlockRows = blockRows * _frame.McuRows;
            int lastColumn = component.BlocksPerLine - 1;
            for (int blockRow = 0; blockRow < blockRows; blockRow++)
            {
                int imageBlockRow = (mcuRow * blockRows) + blockRow;
                int row = (mcuRow * v) + blockRow;
                rows[2] = row;
                rows[1] = imageBlockRow > 0 ? row - 1 : row;
                rows[0] = imageBlockRow > 1 ? row - 2 : rows[1];
                rows[3] = imageBlockRow < imageBlockRows - 1 ? row + 1 : row;
                rows[4] = imageBlockRow < imageBlockRows - 2 ? row + 2 : rows[3];

                // A sliding window, every column starting as column 0 so that narrow images do the right thing.
                for (int r = 0; r < 5; r++)
                    dc.AsSpan(r * 5, 5).Fill(Dc(ci, rows[r], 0));
                for (int column = 0; column <= lastColumn; column++)
                {
                    if (column == 0 && column < lastColumn)
                        for (int r = 0; r < 5; r++)
                            dc[(r * 5) + 3] = dc[(r * 5) + 4] = Dc(ci, rows[r], 1);
                    if (column + 1 < lastColumn)
                        for (int r = 0; r < 5; r++)
                            dc[(r * 5) + 4] = Dc(ci, rows[r], column + 2);

                    Span<short> block = output.AsSpan(((blockRow * _blocksPerLine[ci]) + column) * 64, 64);
                    Estimate(block, dc, bits, q, q00, changeDc);

                    for (int r = 0; r < 5; r++)
                        Array.Copy(dc, (r * 5) + 1, dc, r * 5, 4);
                }
            }
        }
    }

    private int Dc(int component, int blockRow, int blockColumn)
    {
        int v = _frame.Components[component].V;
        int mcuRow = blockRow / v;
        return At(component, mcuRow, blockRow - (mcuRow * v), blockColumn)[0];
    }

    // The estimates of decompress_smooth_data for one block; dc holds DC01..DC25 at indices 0..24.
    private static void Estimate(Span<short> block, int[] dc, int[] bits, ushort[] q, long q00, bool changeDc)
    {
        int DC(int n) => dc[n - 1];

        if (bits[1] != 0 && block[Q01] == 0)
            block[Q01] = Predict(
                q00,
                q[Q01],
                bits[1],
                changeDc
                    ? -DC(1)
                        - DC(2)
                        + DC(4)
                        + DC(5)
                        - (3 * DC(6))
                        + (13 * DC(7))
                        - (13 * DC(9))
                        + (3 * DC(10))
                        - (3 * DC(11))
                        + (38 * DC(12))
                        - (38 * DC(14))
                        + (3 * DC(15))
                        - (3 * DC(16))
                        + (13 * DC(17))
                        - (13 * DC(19))
                        + (3 * DC(20))
                        - DC(21)
                        - DC(22)
                        + DC(24)
                        + DC(25)
                    : (-7 * DC(11)) + (50 * DC(12)) - (50 * DC(14)) + (7 * DC(15))
            );
        if (bits[2] != 0 && block[Q10] == 0)
            block[Q10] = Predict(
                q00,
                q[Q10],
                bits[2],
                changeDc
                    ? -DC(1)
                        - (3 * DC(2))
                        - (3 * DC(3))
                        - (3 * DC(4))
                        - DC(5)
                        - DC(6)
                        + (13 * DC(7))
                        + (38 * DC(8))
                        + (13 * DC(9))
                        - DC(10)
                        + DC(16)
                        - (13 * DC(17))
                        - (38 * DC(18))
                        - (13 * DC(19))
                        + DC(20)
                        + DC(21)
                        + (3 * DC(22))
                        + (3 * DC(23))
                        + (3 * DC(24))
                        + DC(25)
                    : (-7 * DC(3)) + (50 * DC(8)) - (50 * DC(18)) + (7 * DC(23))
            );
        if (bits[3] != 0 && block[Q20] == 0)
            block[Q20] = Predict(
                q00,
                q[Q20],
                bits[3],
                changeDc
                    ? DC(3)
                        + (2 * DC(7))
                        + (7 * DC(8))
                        + (2 * DC(9))
                        - (5 * DC(12))
                        - (14 * DC(13))
                        - (5 * DC(14))
                        + (2 * DC(17))
                        + (7 * DC(18))
                        + (2 * DC(19))
                        + DC(23)
                    : -DC(3) + (13 * DC(8)) - (24 * DC(13)) + (13 * DC(18)) - DC(23)
            );
        if (bits[4] != 0 && block[Q11] == 0)
            block[Q11] = Predict(
                q00,
                q[Q11],
                bits[4],
                changeDc
                    ? -DC(1) + DC(5) + (9 * DC(7)) - (9 * DC(9)) - (9 * DC(17)) + (9 * DC(19)) + DC(21) - DC(25)
                    : DC(10)
                        + DC(16)
                        - (10 * DC(17))
                        + (10 * DC(19))
                        - DC(2)
                        - DC(20)
                        + DC(22)
                        - DC(24)
                        + DC(4)
                        - DC(6)
                        + (10 * DC(7))
                        - (10 * DC(9))
            );
        if (bits[5] != 0 && block[Q02] == 0)
            block[Q02] = Predict(
                q00,
                q[Q02],
                bits[5],
                changeDc
                    ? (2 * DC(7))
                        - (5 * DC(8))
                        + (2 * DC(9))
                        + DC(11)
                        + (7 * DC(12))
                        - (14 * DC(13))
                        + (7 * DC(14))
                        + DC(15)
                        + (2 * DC(17))
                        - (5 * DC(18))
                        + (2 * DC(19))
                    : -DC(11) + (13 * DC(12)) - (24 * DC(13)) + (13 * DC(14)) - DC(15)
            );
        if (!changeDc)
            return;
        if (bits[6] != 0 && block[Q03] == 0)
            block[Q03] = Predict(q00, q[Q03], bits[6], DC(7) - DC(9) + (2 * DC(12)) - (2 * DC(14)) + DC(17) - DC(19));
        if (bits[7] != 0 && block[Q12] == 0)
            block[Q12] = Predict(q00, q[Q12], bits[7], DC(7) - (3 * DC(8)) + DC(9) - DC(17) + (3 * DC(18)) - DC(19));
        if (bits[8] != 0 && block[Q21] == 0)
            block[Q21] = Predict(q00, q[Q21], bits[8], DC(7) - DC(9) - (3 * DC(12)) + (3 * DC(14)) + DC(17) - DC(19));
        if (bits[9] != 0 && block[Q30] == 0)
            block[Q30] = Predict(q00, q[Q30], bits[9], DC(7) + (2 * DC(8)) + DC(9) - DC(17) - (2 * DC(18)) - DC(19));
        // The DC is at least partly known (smoothing_ok), so it is always interpolated here.
        block[0] = Predict(
            q00,
            q00,
            0,
            (-2 * DC(1))
                - (6 * DC(2))
                - (8 * DC(3))
                - (6 * DC(4))
                - (2 * DC(5))
                - (6 * DC(6))
                + (6 * DC(7))
                + (42 * DC(8))
                + (6 * DC(9))
                - (6 * DC(10))
                - (8 * DC(11))
                + (42 * DC(12))
                + (152 * DC(13))
                + (42 * DC(14))
                - (8 * DC(15))
                - (6 * DC(16))
                + (6 * DC(17))
                + (42 * DC(18))
                + (6 * DC(19))
                - (6 * DC(20))
                - (2 * DC(21))
                - (6 * DC(22))
                - (8 * DC(23))
                - (6 * DC(24))
                - (2 * DC(25))
        );
    }

    // num / (Q << 8) rounded half away from zero; a coefficient with Al > 0 bits still unknown is kept below 1 << Al.
    private static short Predict(long q00, long q, int al, int sum)
    {
        long num = q00 * sum;
        long magnitude = ((q << 7) + Math.Abs(num)) / (q << 8);
        int pred = unchecked((int)magnitude);
        if (al > 0 && pred >= 1 << al)
            pred = (1 << al) - 1;
        return unchecked((short)(num >= 0 ? pred : -pred));
    }
}
