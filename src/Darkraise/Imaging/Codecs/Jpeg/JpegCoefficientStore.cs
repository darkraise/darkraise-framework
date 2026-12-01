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
/// add to it in any order, and <see cref="Finish"/> hands every row to the callback in turn. A row holds every block an
/// MCU row covers, padding blocks past a component's edge included.
/// </summary>
internal sealed class JpegCoefficientStore : IJpegCoefficientSink
{
    private readonly JpegFrame _frame;
    private readonly Action<int> _rowComplete;
    private readonly bool _wholeImage;

    // [component][slot]: one slot per MCU row in whole-image mode, one slot in single-MCU-row mode.
    private readonly short[][][] _rows;
    private readonly int[] _blocksPerLine;
    private readonly short[][] _multipliers;
    private readonly bool[] _latched;
    private int _row;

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
        _multipliers = new short[count][];
        _latched = new bool[count];
        for (int i = 0; i < count; i++)
        {
            JpegComponent component = frame.Components[i];
            _blocksPerLine[i] = BlocksPerLine(frame, component);
            _multipliers[i] = new short[64];
            _rows[i] = new short[slots][];
            for (int slot = 0; slot < slots; slot++)
                _rows[i][slot] = AllocationHook.Allocate<short>((long)_blocksPerLine[i] * component.V * 64);
        }
    }

    /// <summary>
    /// Creates a whole-image store after checking its size, every component's MCU rows at 64 coefficients of 2 bytes a
    /// block, against <see cref="DecodeLimits.MaxDecompressedBytes"/>. No table is latched until <see cref="Latch"/>.
    /// </summary>
    /// <exception cref="ImageLimitExceededException">The store would pass the limit.</exception>
    public static JpegCoefficientStore WholeImage(JpegFrame frame, DecodeLimits limits, Action<int> rowComplete)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(limits);
        long bytes = 0;
        foreach (JpegComponent component in frame.Components)
            bytes += (long)BlocksPerLine(frame, component) * frame.McuRows * component.V * 64 * sizeof(short);
        if (bytes > limits.MaxDecompressedBytes)
            throw new ImageLimitExceededException(
                $"The JPEG's coefficient store needs {bytes} bytes; the limit is {limits.MaxDecompressedBytes}."
            );
        return new JpegCoefficientStore(frame, rowComplete, wholeImage: true);
    }

    /// <summary>The MCU row the store holds, or the one the output pass is at.</summary>
    public int CurrentMcuRow => _row;

    /// <summary>
    /// Latches the quantization table of each of <paramref name="scan"/>'s components that has none yet, as libjpeg's
    /// <c>latch_quant_tables</c> does when a component's first scan starts; a later DQT does not change it.
    /// </summary>
    /// <exception cref="ArgumentException">A component's table is missing.</exception>
    public void Latch(JpegScan scan, ushort[]?[] quantTables)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(quantTables);
        foreach (JpegComponent component in scan.Components)
            if (!_latched[component.Index])
                LatchComponent(component.Index, quantTables);
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">In single-MCU-row mode, the block belongs to an MCU row before the current one.</exception>
    public Span<short> Block(int component, int blockRow, int blockColumn)
    {
        int v = _frame.Components[component].V;
        int mcuRow = blockRow / v;
        if (_wholeImage)
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)mcuRow, (uint)_frame.McuRows, nameof(blockRow));
        else if (mcuRow != _row)
            AdvanceTo(mcuRow);
        return At(component, mcuRow, blockRow - (mcuRow * v), blockColumn);
    }

    /// <summary>
    /// Single-MCU-row mode: completes the current MCU row and every later one, those with no data left zero. Whole-image
    /// mode: hands every MCU row to the row callback in order.
    /// </summary>
    public void Finish()
    {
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
        _rowComplete(_row);
        if (!_wholeImage)
            foreach (short[][] slots in _rows)
                Array.Clear(slots[0]);
        _row++;
    }
}
