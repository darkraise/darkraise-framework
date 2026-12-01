// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdcoefct.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>
/// The coefficients of a single-scan decode, one MCU row at a time, as <c>jdcoefct.c</c>'s single-pass buffer holds
/// them, with the quantization tables latched for the IDCT. A row holds every block an MCU row covers, padding blocks
/// past a component's edge included. When a scan decoder asks for a block of a later MCU row, the current row is
/// complete: it is handed to the row callback, then cleared for the next row.
/// </summary>
internal sealed class JpegCoefficientStore : IJpegCoefficientSink
{
    private readonly JpegFrame _frame;
    private readonly Action<int> _rowComplete;
    private readonly short[][] _blocks;
    private readonly int[] _blocksPerLine;
    private readonly short[][] _multipliers;
    private int _row;

    /// <summary>Creates the store for <paramref name="frame"/>, latching each component's quantization table.</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="quantTables">The quantization tables in natural order, by slot; each component's table must be present.</param>
    /// <param name="rowComplete">Called with each MCU row's index once its coefficients are complete.</param>
    public JpegCoefficientStore(JpegFrame frame, ushort[]?[] quantTables, Action<int> rowComplete)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(quantTables);
        ArgumentNullException.ThrowIfNull(rowComplete);
        _frame = frame;
        _rowComplete = rowComplete;
        int count = frame.Components.Length;
        _blocks = new short[count][];
        _blocksPerLine = new int[count];
        _multipliers = new short[count][];
        for (int i = 0; i < count; i++)
        {
            JpegComponent component = frame.Components[i];
            _blocksPerLine[i] = Math.Max(frame.McusPerLine * component.H, component.BlocksPerLine);
            _blocks[i] = new short[_blocksPerLine[i] * component.V * 64];
            ushort[] table =
                quantTables[component.QuantTable]
                ?? throw new ArgumentException($"Quantization table {component.QuantTable} is missing.", nameof(quantTables));
            // ISLOW_MULT_TYPE is a 16-bit short at 8 bits: a 16-bit table value over 32767 wraps, as in libjpeg.
            _multipliers[i] = new short[64];
            for (int k = 0; k < 64; k++)
                _multipliers[i][k] = unchecked((short)table[k]);
        }
    }

    /// <summary>The MCU row the store holds.</summary>
    public int CurrentMcuRow => _row;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The block belongs to an MCU row before the current one.</exception>
    public Span<short> Block(int component, int blockRow, int blockColumn)
    {
        int v = _frame.Components[component].V;
        int mcuRow = blockRow / v;
        if (mcuRow != _row)
            AdvanceTo(mcuRow);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(
            (uint)blockColumn,
            (uint)_blocksPerLine[component],
            nameof(blockColumn)
        );
        return _blocks[component].AsSpan((((blockRow - (mcuRow * v)) * _blocksPerLine[component]) + blockColumn) * 64, 64);
    }

    /// <summary>Completes the current MCU row and every later one, those with no data left zero.</summary>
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
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(
            (uint)blockColumn,
            (uint)_blocksPerLine[component],
            nameof(blockColumn)
        );
        return _blocks[component].AsSpan(((within * _blocksPerLine[component]) + blockColumn) * 64, 64);
    }

    /// <summary>The IDCT multipliers of a component: its latched quantization table in natural order.</summary>
    public ReadOnlySpan<short> Multipliers(int component) => _multipliers[component];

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
        foreach (short[] blocks in _blocks)
            Array.Clear(blocks);
        _row++;
    }
}
