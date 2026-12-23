// Origin: https://dechifro.org/dcraw/dcraw.c (lossless_dng_load_raw, adobe_copy_pixel)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Darkraise.Imaging.Formats.Raw.Compression;

/// <summary>
/// Puts the samples of one segment after the other where they belong in the frame. A payload hands them over in stored
/// order in runs of any length, so the rows of a JPEG frame need not be the segment's.
/// </summary>
internal sealed class RawSegmentPlacer(RawSegmentLayout layout, RawFrame frame)
{
    private readonly int _channels = frame.Channels;
    private readonly long _rowSamples = (long)layout.SegmentWidth * frame.Channels;
    private readonly int _segmentsAcross = (int)RawSegments.Count(frame.Width, layout.SegmentWidth);
    private readonly bool _blocks = layout.BlockRows > 1 || layout.BlockColumns > 1;
    private int _left;
    private int _top;
    private long _next;
    private long _wanted;

    /// <summary>Whether every sample of the segment that lies in the picture is there.</summary>
    public bool IsFull => _next >= _wanted;

    /// <summary>The samples still wanted, those right of the picture included, those below it not.</summary>
    public long Wanted => _wanted - _next;

    public void Start(int segment)
    {
        _left = segment % _segmentsAcross * layout.SegmentWidth;
        _top = segment / _segmentsAcross * layout.SegmentHeight;
        long rows = Math.Min(layout.SegmentHeight, frame.Height - _top);

        // A block holds its rows together, so the last ones may lie behind some of the blocks' rows below the picture.
        _wanted = RawSegments.Count(rows, layout.BlockRows) * layout.BlockRows * _rowSamples;
        _next = 0;
    }

    /// <summary>Places the next samples; those past the segment's last are ignored.</summary>
    /// <typeparam name="T"><see cref="ushort"/> for an integer frame, <see cref="float"/> for a floating-point one.</typeparam>
    public void Write<T>(ReadOnlySpan<T> samples)
        where T : unmanaged
    {
        samples = samples[..(int)Math.Min(samples.Length, Wanted)];
        while (!samples.IsEmpty)
        {
            long row;
            long column;
            long run;
            if (_blocks)
            {
                long across = layout.BlockColumns * (long)_channels;
                (long block, long inBlock) = Math.DivRem(_next, across * layout.BlockRows);
                (long blockRow, long blockColumn) = Math.DivRem(block, _rowSamples / across);
                (row, column) = Math.DivRem(inBlock, across);
                run = across - column;
                row += blockRow * layout.BlockRows;
                column += blockColumn * across;
            }
            else
            {
                (row, column) = Math.DivRem(_next, _rowSamples);
                run = _rowSamples - column;
            }

            int length = (int)Math.Min(run, samples.Length);
            PlaceRun(_top + row, column, samples[..length]);
            samples = samples[length..];
            _next += length;
        }
    }

    // row counts from the stored picture's top, column in samples from the segment's left.
    private void PlaceRun<T>(long row, long column, ReadOnlySpan<T> run)
        where T : unmanaged
    {
        long visible = Math.Min((long)(frame.Width - _left) * _channels - column, run.Length);
        if (visible <= 0 || row >= frame.Height)
            return;

        run = run[..(int)visible];
        Span<T> target = FrameRow<T>(PicturePosition((int)row, frame.Height, layout.RowInterleave, out _));
        int start = _left * _channels + (int)column;
        if (layout.ColumnInterleave == 1)
        {
            run.CopyTo(target[start..]);
            return;
        }

        (int x, int channel) = Math.DivRem(start, _channels);
        int place = PicturePosition(x, frame.Width, layout.ColumnInterleave, out int left);
        foreach (T sample in run)
        {
            target[place * _channels + channel] = sample;
            if (++channel < _channels)
                continue;
            channel = 0;
            x++;
            if (--left > 0)
                place += layout.ColumnInterleave;
            else if (x < frame.Width)
                place = PicturePosition(x, frame.Width, layout.ColumnInterleave, out left);
        }
    }

    // The place of a stored row or column in the picture, whose every factor-th ones are stored first, then those after
    // them; left counts the ones from here to the end of the field. The first length % factor fields have one more.
    private static int PicturePosition(int stored, int length, int factor, out int left)
    {
        (int size, int longer) = Math.DivRem(length, factor);
        int field;
        int inField;
        if (stored < longer * (long)(size + 1))
        {
            (field, inField) = Math.DivRem(stored, size + 1);
            left = size + 1 - inField;
        }
        else
        {
            (field, inField) = Math.DivRem(stored - longer * (size + 1), size);
            field += longer;
            left = size - inField;
        }

        return inField * factor + field;
    }

    private Span<T> FrameRow<T>(int y)
        where T : unmanaged =>
        Unsafe.SizeOf<T>() == sizeof(ushort)
            ? MemoryMarshal.Cast<ushort, T>(frame.Row(y))
            : MemoryMarshal.Cast<float, T>(frame.FloatRow(y));
}
