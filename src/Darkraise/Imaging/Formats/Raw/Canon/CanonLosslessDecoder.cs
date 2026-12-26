// Origin: https://dechifro.org/dcraw/dcraw.c (lossless_jpeg_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Canon;

/// <summary>How a CR2 cuts its picture into columns of blocks, which its JPEG stream holds one after the other.</summary>
/// <param name="Count">The slices before the last one; 0 for a picture in one piece.</param>
/// <param name="Width">The samples of a row of one of them.</param>
/// <param name="LastWidth">The samples of a row of the last one.</param>
internal readonly record struct CanonSlices(int Count, int Width, int LastWidth)
{
    /// <summary>Tag 50752; no slices when it holds none.</summary>
    public static CanonSlices Read(ReadOnlySpan<ulong> numbers) =>
        numbers.Length >= 3 && numbers[0] is > 0 and <= ushort.MaxValue
            ? new CanonSlices((int)numbers[0], (ushort)numbers[1], (ushort)numbers[2])
            : default;
}

/// <summary>Reads the lossless JPEG stream of a CR2, or of the EOS-1D's TIFF, into a frame.</summary>
/// <remarks>
/// The samples of the stream follow each other through a slice row by row, then through the next one, whatever the rows of
/// the JPEG frame are: one with four components holds two rows of the sensor or more.
/// </remarks>
internal static class CanonLosslessDecoder
{
    // The sensor of this width whose streams start two samples before its picture does.
    private const int LateWidth = 3984;
    private const int Late = 2;

    /// <summary>Writes every row of the frame.</summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">The stream's first byte.</param>
    /// <param name="length">The bytes it may take.</param>
    /// <param name="slices">The slices.</param>
    /// <param name="frame">A frame of one channel.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="MalformedFileException">The stream is damaged, or a slice that is needed has no width.</exception>
    public static void Decode(
        IByteSource source,
        long offset,
        long length,
        CanonSlices slices,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        using LosslessJpegReader reader = Open(source, offset, length, (long)frame.Width * frame.Height, frame, context);
        if (reader.LumaSamples != 1)
            throw new UnsupportedFormatException("The CR2's samples of a full picture are subsampled.");

        // Slices that do not make up the width leave places out.
        if (slices.Count != 0 && slices.Count * (long)slices.Width + slices.LastWidth != frame.Width)
        {
            for (int y = 0; y < frame.Height; y++)
                frame.Row(y).Clear();
        }

        int rowSamples = reader.Width * reader.SamplesPerUnit;
        byte[] rented = CodecBuffers.Rent(rowSamples * sizeof(ushort));
        try
        {
            Span<ushort> row = MemoryMarshal.Cast<byte, ushort>(rented.AsSpan())[..rowSamples];
            var writer = new Writer(slices, frame);
            for (int y = 0; y < reader.Height; y++)
            {
                reader.ReadRow(row);
                writer.Write(row);
            }

            if (reader.Height * (long)rowSamples < (long)frame.Width * frame.Height)
                throw new MalformedFileException("The CR2's JPEG stream holds fewer samples than its picture.");
        }
        finally
        {
            CodecBuffers.Return(rented);
        }

        if (frame.Width == LateWidth && slices.Count != 0)
            MoveLateSamples(frame);
    }

    /// <summary>
    /// Opens a CR2's stream when the limit holds, beside the frame, the reader's window and row and a row of the caller's.
    /// </summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">The stream's first byte.</param>
    /// <param name="length">The bytes it may take.</param>
    /// <param name="samples">The most samples the stream may have.</param>
    /// <param name="frame">The frame the samples go to.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="ImageLimitExceededException">MaxDecompressedBytes does not hold them.</exception>
    public static LosslessJpegReader Open(
        IByteSource source,
        long offset,
        long length,
        long samples,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        const int Rows = 2;
        const int Window = LosslessJpegReader.WindowBytes;
        context.WorkersBeside(frame, 0, Window, 1);
        return LosslessJpegReader.Open(
            source,
            offset,
            length,
            samples,
            (context.BytesBeside(frame) - Window) / Rows,
            false,
            context
        );
    }

    private static void MoveLateSamples(RawFrame frame)
    {
        for (int y = 0; y < frame.Height; y++)
        {
            Span<ushort> row = frame.Row(y);
            row[Late..].CopyTo(row);
            if (y + 1 < frame.Height)
                frame.Row(y + 1)[..Late].CopyTo(row[^Late..]);
            else
                row[^Late..].Clear();
        }
    }

    private struct Writer(CanonSlices slices, RawFrame frame)
    {
        private int _slice;
        private long _left;
        private int _width = slices.Count == 0 ? frame.Width : slices.Width;
        private int _row;
        private int _column;

        public void Write(ReadOnlySpan<ushort> samples)
        {
            while (!samples.IsEmpty && _slice <= slices.Count)
            {
                if (_width == 0)
                    throw new MalformedFileException("The CR2 states a slice of no width.");

                int run = Math.Min(_width - _column, samples.Length);
                Place(_row * (long)frame.Width + _left + _column, samples[..run]);
                samples = samples[run..];
                _column += run;
                if (_column == _width)
                    NextRow();
            }
        }

        private void NextRow()
        {
            _column = 0;
            if (++_row < frame.Height)
                return;

            _row = 0;
            _slice++;
            _left += _width;
            _width = _slice == slices.Count ? slices.LastWidth : slices.Width;
        }

        // A slice that reaches past the right edge goes on in the next row.
        private readonly void Place(long index, ReadOnlySpan<ushort> samples)
        {
            long y = index / frame.Width;
            int x = (int)(index % frame.Width);
            for (; !samples.IsEmpty && y < frame.Height; y++, x = 0)
            {
                int run = Math.Min(frame.Width - x, samples.Length);
                samples[..run].CopyTo(frame.Row((int)y)[x..]);
                samples = samples[run..];
            }
        }
    }
}
