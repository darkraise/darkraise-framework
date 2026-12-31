// Origin: https://dechifro.org/dcraw/dcraw.c (phase_one_flat_field)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>
/// A flat field: gains at the crossings of a grid, interpolated between them. One field serves every sample, or one the red
/// samples and one the blue.
/// </summary>
internal sealed class PhaseOneFlatField : AreaCorrection
{
    private const int HeadBytes = 16;
    private const int RowsPerBatch = 32;

    private readonly PhaseOneBlock _block;
    private readonly long _at;
    private readonly bool _isFloat;
    private readonly bool _isRedAndBlue;
    private readonly PhaseOneDirectory _file;
    private readonly int _columns;
    private readonly int _columnStep;
    private readonly int _rows;
    private readonly int _rowStep;

    private PhaseOneFlatField(
        RawArea area,
        PhaseOneBlock block,
        long at,
        bool isFloat,
        bool isRedAndBlue,
        PhaseOneDirectory file,
        (int Columns, int Step) across,
        (int Rows, int Step) down
    )
        : base(area)
    {
        _block = block;
        _at = at;
        _isFloat = isFloat;
        _isRedAndBlue = isRedAndBlue;
        _file = file;
        (_columns, _columnStep) = across;
        (_rows, _rowStep) = down;
        Bytes = HeadBytes + (long)_rows * Nodes * (isFloat ? sizeof(float) : sizeof(ushort));
    }

    /// <summary>The bytes of the file it reads.</summary>
    public long Bytes { get; }

    private int Fields => _isRedAndBlue ? 2 : 1;

    // The numbers of one row of the grid.
    private int Nodes => _columns * Fields;

    // The grid's columns up to the first one past a picture: a grid may go on far beyond it.
    private int Reach(int width) => (int)Math.Min(_columns, Math.Max(0, width - (long)Area.Left) / _columnStep + 2);

    /// <summary>Reads the head of a field; null when it has no place for a sample.</summary>
    /// <param name="block">The file's corrections.</param>
    /// <param name="at">The field.</param>
    /// <param name="isFloat">Whether its gains are floats, not words in units of 1/32768.</param>
    /// <param name="isRedAndBlue">Whether it holds two gains a crossing, for red and for blue.</param>
    /// <param name="file">Where the colours are.</param>
    /// <exception cref="MalformedFileException">It lies outside the block.</exception>
    public static PhaseOneFlatField? Read(PhaseOneBlock block, long at, bool isFloat, bool isRedAndBlue, PhaseOneDirectory file)
    {
        (int left, int top) = (block.U16(at), block.U16(at + 2));
        (int width, int height) = (block.U16(at + 4), block.U16(at + 6));
        (int columnStep, int rowStep) = (block.U16(at + 8), block.U16(at + 10));
        if (width == 0 || height == 0 || columnStep == 0 || rowStep == 0)
            return null;

        // The last step of the grid gets no gains, whether it is whole or not.
        var area = new RawArea(
            (uint)top,
            (uint)left,
            (uint)(top + Math.Max(0, height - rowStep)),
            (uint)(left + Math.Max(0, width - columnStep)),
            0,
            1,
            1,
            1
        );
        var field = new PhaseOneFlatField(
            area,
            block,
            at,
            isFloat,
            isRedAndBlue,
            file,
            ((width + columnStep - 1) / columnStep, columnStep),
            ((height + rowStep - 1) / rowStep, rowStep)
        );
        block.Part(at, field.Bytes);
        return field;
    }

    public override long ExtraBytes(int width, int height, int channels) =>
        (long)(RowsPerBatch + 2) * Reach(width) * Fields * sizeof(float);

    public override RawPicture Apply(RawPicture picture, RawDecodeContext context)
    {
        RawArea.Span inside = Area.Inside(picture);
        if (inside.Samples == 0)
            return picture;

        int nodes = Reach(picture.Width) * Fields;
        float[] all = AllocationHook.Allocate<float>((long)(RowsPerBatch + 2) * nodes);
        Memory<float> batch = all.AsMemory(2 * nodes);
        int y = inside.Top;
        int bottom = inside.Top + inside.Rows;
        ReadGains(0, all.AsSpan(0, nodes));
        for (int gridRow = 1; gridRow < _rows && y < bottom; gridRow++)
        {
            Span<float> gains = all.AsSpan(0, nodes);
            Span<float> steps = all.AsSpan(nodes, nodes);
            ReadGains(gridRow, steps);
            for (int i = 0; i < nodes; i++)
                steps[i] = (steps[i] - gains[i]) / _rowStep;

            int end = Math.Min(y + _rowStep, bottom);
            while (y < end)
            {
                int first = y;
                int count = Math.Min(RowsPerBatch, end - y);
                for (int line = 0; line < count; line++)
                {
                    all.AsSpan(0, nodes).CopyTo(batch.Span.Slice(line * nodes, nodes));
                    AddTo(all.AsSpan(0, nodes), all.AsSpan(nodes, nodes));
                }

                CorrectionRows.Run(
                    count,
                    context,
                    line => Scale(picture.Row(first + line), first + line, batch.Span.Slice(line * nodes, nodes))
                );
                y += count;
            }
        }

        return picture;
    }

    private static void AddTo(Span<float> gains, ReadOnlySpan<float> steps)
    {
        for (int i = 0; i < gains.Length; i++)
            gains[i] += steps[i];
    }

    // One row of the grid: with two fields, those of red come first in the result; the file has a pair a crossing.
    private void ReadGains(int row, Span<float> gains)
    {
        int size = _isFloat ? sizeof(float) : sizeof(ushort);
        long at = _at + HeadBytes + (long)row * Nodes * size;
        int fields = Fields;
        int columns = gains.Length / fields;
        for (int i = 0; i < gains.Length; i++, at += size)
            gains[i % fields * columns + i / fields] = _isFloat ? _block.F32(at) : _block.U16(at) / 32768f;
    }

    private void Scale(Span<ushort> row, int y, ReadOnlySpan<float> gains)
    {
        int left = (int)Area.Left;
        int right = Math.Min((int)Area.Right, row.Length);
        int colour = _isRedAndBlue ? _file.ColorAt(left, y) : 0;
        if (_isRedAndBlue)
            gains = colour is 0 or 1 ? gains[..(gains.Length / 2)] : gains[(gains.Length / 2)..];

        // Green has no gain here, but a column of green moves the gain on.
        for (int x = 1; x < gains.Length; x++)
        {
            float gain = gains[x - 1];
            float step = (gains[x] - gain) / _columnStep;
            int start = left + (x - 1) * _columnStep;
            int end = Math.Min(start + _columnStep, right);
            for (int column = start; column < end; column++)
            {
                if (!_isRedAndBlue || ((column - left ^ colour) & 1) == 0)
                    row[column] = PhaseOneSamples.Clip(row[column] * gain);
                gain += step;
            }
        }
    }
}
