// Origin: https://www.libraw.org LibRaw/src/decoders/pana8.cpp and metadata/tiff.cpp (parse_tiff_ifd)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

/// <summary>
/// Panasonic's raw format 8: up to five strips side by side, each coded on its own. A strip is cells of 2x2 samples, each
/// predicted from the same place of the cell before; the codes, their meaning and the curve of the samples are in the file.
/// </summary>
internal sealed unsafe class PanasonicStrips
{
    private const int MostStrips = 5;
    private const int CurveLength = 1 << 16;
    private const int Symbols = 17;
    private const int CodeBits = 16;
    private const int Cell = 4;
    private const int TableBytes = CurveLength * sizeof(ushort) + (1 << CodeBits);

    // By the next 16 bits: the number of the code they start with, or that of the last one, which has no bits, for none.
    private readonly byte[] _numberOf = AllocationHook.Allocate<byte>(1 << CodeBits);
    private readonly Code[] _codes = new Code[Symbols + 1];
    private readonly int[] _first = new int[Cell];
    private readonly ushort[]? _curve;
    private readonly int _max;
    private readonly (int Left, int Width, long Offset, long Length)[] _strips;

    private PanasonicStrips(IByteSource source, Tags tags, RawFrame frame)
    {
        ReadCodes(tags);
        for (int i = 0; i < Cell; i++)
            _first[i] = tags.Number((ushort)(0x3C + i));
        _max = tags.Number(0x3B);
        _curve = ReadCurve(tags, _max);
        _strips = ReadStrips(source, tags, frame);
    }

    /// <summary>Fills the frame, its strips on the context's workers.</summary>
    /// <param name="source">The file.</param>
    /// <param name="reader">Reads the directory's values.</param>
    /// <param name="directory">The first directory, which holds the places of the strips and their tables.</param>
    /// <param name="frame">A frame of one channel.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="MalformedFileException">A table or a strip is damaged.</exception>
    /// <exception cref="ImageLimitExceededException">The strips or the memory of the decode pass a limit.</exception>
    public static void Decode(IByteSource source, TiffReader reader, TiffIfd directory, RawFrame frame, RawDecodeContext context)
    {
        int workers = context.WorkersBeside(frame, TableBytes, WindowBits.WindowBytes, MostStrips);
        var file = new PanasonicStrips(source, new Tags(reader, directory), frame);
        long stored = file._strips.Sum(strip => strip.Length);
        if (stored > context.Limits.MaxInputBytes)
        {
            throw new ImageLimitExceededException(
                $"The raw samples take {stored} bytes; a decode may read {context.Limits.MaxInputBytes}."
            );
        }

        byte[][] windows = new byte[Math.Min(workers, file._strips.Length)][];
        int ready = 0;
        try
        {
            for (; ready < windows.Length; ready++)
                windows[ready] = CodecBuffers.Rent(WindowBits.WindowBytes);

            var runner = new BandRunner(file._strips.Length, context.CancellationToken);
            runner.Run(windows, (window, strip) => file.DecodeStrip(source, strip, window, frame, runner), (_, _) => { });
        }
        finally
        {
            for (int i = 0; i < ready; i++)
                CodecBuffers.Return(windows[i]);
        }
    }

    // False when the run has stopped.
    private bool DecodeStrip(IByteSource source, int index, byte[] window, RawFrame frame, BandRunner runner)
    {
        (int left, int width, long offset, long length) = _strips[index];
        Span<int> line = stackalloc int[Cell];
        _first.CopyTo(line);
        fixed (byte* pinned = window)
        {
            var bits = new WindowBits(source, offset, length, pinned, lowestFirst: true);
            for (int y = 0; y < frame.Height; y += 2)
            {
                if (!runner.Continue())
                    return false;

                Span<ushort> upper = frame.Row(y).Slice(left, width);
                Span<ushort> lower = frame.Row(y + 1).Slice(left, width);
                (int upperLeft, int upperRight, int lowerLeft, int lowerRight) = (line[0], line[1], line[2], line[3]);
                for (int x = 0; x < upper.Length; x += 2)
                {
                    upperLeft = Next(ref bits, upperLeft);
                    lowerLeft = Next(ref bits, lowerLeft);
                    upperRight = Next(ref bits, upperRight);
                    lowerRight = Next(ref bits, lowerRight);
                    if (x == 0)
                        (line[0], line[1], line[2], line[3]) = (upperLeft, upperRight, lowerLeft, lowerRight);
                    upper[x] = (ushort)upperLeft;
                    upper[x + 1] = (ushort)upperRight;
                    lower[x] = (ushort)lowerLeft;
                    lower[x + 1] = (ushort)lowerRight;
                }

                if (!bits.IsWithinRange)
                    throw new MalformedFileException($"Strip {index} of the Panasonic samples ends before its rows do.");
                Bend(upper);
                Bend(lower);
            }
        }

        return true;
    }

    private void Bend(Span<ushort> row)
    {
        for (int x = 0; _curve is not null && x < row.Length; x++)
            row[x] = _curve[row[x]];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Next(ref WindowBits bits, int predicted)
    {
        ulong next = bits.Peek32();
        ref readonly Code code = ref _codes[_numberOf[next >> (64 - CodeBits)]];
        if (code.Bits == 0)
            ThrowNoCode();

        // The first bit after a code is the sign, even when nothing of the difference is stored.
        next <<= code.Bits;
        int difference = (ushort)((int)(next >> (64 - CodeBits)) >> (CodeBits - code.Stored) << code.Dropped);
        difference += (long)next >= 0 ? code.WhenNegative : code.WhenPositive;
        bits.Skip(code.Bits + code.Stored);
        return Math.Clamp(predicted + difference, 0, _max);
    }

    private static void ThrowNoCode() =>
        throw new MalformedFileException("The Panasonic samples hold bits that are none of their codes.");

    private void ReadCodes(Tags tags)
    {
        const int MostDropped = 0x1F;
        byte[] codes = tags.Table(0x40, 70) ?? throw new MalformedFileException("The Panasonic file has no table of its codes.");
        byte[] droppedBits = tags.Table(0x41, 36) ?? new byte[36];
        int count = Math.Min((int)tags.U16(codes, 0), Symbols);
        int droppedCount = tags.U16(droppedBits, 0);

        // The number of a code is the count of bits of its difference; the lowest ones may not be stored, and half of what they
        // could be stands for them. The first of two codes that start alike is the one that counts.
        _numberOf.AsSpan().Fill(Symbols);
        for (int i = count - 1; i >= 0; i--)
        {
            int length = Math.Min((int)tags.U16(codes, 2 + i * 4), CodeBits);
            if (length == 0)
                continue;

            int dropped = i < droppedCount ? tags.U16(droppedBits, 2 + i * 2) & MostDropped : 0;
            int half = dropped == 0 ? 0 : 1 << (dropped - 1);
            _codes[i] = new Code
            {
                Bits = (byte)length,
                Stored = (byte)Math.Max(i - dropped, 0),
                Dropped = (byte)dropped,
                WhenPositive = half,
                WhenNegative = i == 0 ? half : half + (-1 << i) + (dropped == 0 ? 1 : 0),
            };
            int first = tags.U16(codes, 4 + i * 4) & ((1 << length) - 1);
            _numberOf.AsSpan(first << (CodeBits - length), 1 << (CodeBits - length)).Fill((byte)i);
        }
    }

    // Up to six pieces, each from a first value on, widened or narrowed by a power of two; null when nothing changes.
    private static ushort[]? ReadCurve(Tags tags, int max)
    {
        const int Pieces = 6;
        Span<uint> slopes = stackalloc uint[Pieces];
        Span<uint> starts = stackalloc uint[Pieces];
        slopes.Clear();
        starts.Clear();
        if (tags.Table(0x39, 26) is { } slopeTable)
        {
            for (int i = 0; i < Math.Min((int)tags.U16(slopeTable, 0), Pieces); i++)
                slopes[i] = tags.U32(slopeTable, 2 + i * 4);
        }

        if (tags.Table(0x3A, 26) is { } startTable)
        {
            for (int i = 0; i < Math.Min((int)tags.U16(startTable, 0), Pieces); i++)
                starts[i] = tags.U16(startTable, 4 + i * 4);
        }

        ushort[] curve = AllocationHook.Allocate<ushort>(CurveLength);
        bool isChanged = false;
        for (int value = 0; value < curve.Length; value++)
        {
            int piece = 0;
            while (piece < Pieces - 1 && value >= starts[piece + 1])
                piece++;
            curve[value] = (ushort)Math.Min(Bend((uint)value - starts[piece], slopes[piece], piece == Pieces - 1), (uint)max);
            isChanged |= curve[value] != value;
        }

        return isChanged ? curve : null;
    }

    private static uint Bend(uint value, uint slope, bool isLast)
    {
        const uint Widens = 0x10;
        const int Full = 31;
        const int Empty = 15;
        int shift = (int)(slope & 0x1F);
        return shift switch
        {
            Full => isLast ? ushort.MaxValue : 0u,
            _ when (slope & Widens) != 0 => value << (int)(slope & 0xF),
            Empty => 0,
            0 => value,
            _ => (value + (1u << (shift - 1))) >> shift,
        };
    }

    private static (int Left, int Width, long Offset, long Length)[] ReadStrips(IByteSource source, Tags tags, RawFrame frame)
    {
        int count = tags.Number(0x42);
        byte[]? offsets = tags.Table(0x44, 50);
        byte[]? lefts = tags.Table(0x45, 50);
        byte[]? sizes = tags.Table(0x46, 50);
        byte[]? widths = tags.Table(0x47, 26);
        byte[]? heights = tags.Table(0x48, 26);
        if (count is 0 or > MostStrips || offsets is null || lefts is null || sizes is null || widths is null || heights is null)
            throw new MalformedFileException("The Panasonic file does not say where the strips of its samples are.");

        var strips = new (int Left, int Width, long Offset, long Length)[count];
        for (int i = 0; i < count; i++)
        {
            // The size is in bits.
            var strip = (
                Left: (int)Math.Min(tags.U32(lefts, 2 + i * 4), int.MaxValue),
                Width: (int)tags.U16(widths, 2 + i * 2),
                Offset: (long)tags.U32(offsets, 2 + i * 4),
                Length: (tags.U32(sizes, 2 + i * 4) + 7L) / 8
            );
            int height = tags.U16(heights, 2 + i * 2);
            if (height != frame.Height || strip.Width == 0 || strip.Width % 2 != 0 || height % 2 != 0)
                throw new MalformedFileException($"Strip {i} of the Panasonic samples is {strip.Width}x{height}.");
            if (strip.Length == 0 || strip.Offset + strip.Length > source.Length)
                throw new MalformedFileException($"Strip {i} of the Panasonic samples is not in the file.");
            strips[i] = strip;
        }

        Array.Sort(strips, (one, other) => one.Left.CompareTo(other.Left));
        int next = 0;
        foreach ((int left, int width, _, _) in strips)
        {
            if (left != next)
                throw new MalformedFileException("The strips of the Panasonic samples do not lie side by side.");
            next += width;
        }

        return next == frame.Width
            ? strips
            : throw new MalformedFileException(
                $"The strips of the Panasonic samples are {next} samples wide, not {frame.Width}."
            );
    }

    private struct Code
    {
        public byte Bits;
        public byte Stored;
        public byte Dropped;
        public int WhenPositive;
        public int WhenNegative;
    }

    /// <summary>The directory's numbers, and its tables, which start with the count of their values.</summary>
    private sealed class Tags(TiffReader reader, TiffIfd directory)
    {
        private const ushort Undefined = 7;

        public int Number(ushort tag)
        {
            const ushort Short = 3;
            if (directory.Find(tag) is not { Type: Short, Count: 1 } entry)
                return 0;

            Span<byte> bytes = stackalloc byte[sizeof(ushort)];
            reader.ReadBytes(entry, bytes);
            return U16(bytes, 0);
        }

        // Null when the directory has none of this form.
        public byte[]? Table(ushort tag, int bytes) =>
            directory.Find(tag) is { Type: Undefined } entry && entry.Count == (ulong)bytes ? reader.ReadBytes(entry) : null;

        public ushort U16(ReadOnlySpan<byte> bytes, int at) =>
            reader.LittleEndian
                ? BinaryPrimitives.ReadUInt16LittleEndian(bytes[at..])
                : BinaryPrimitives.ReadUInt16BigEndian(bytes[at..]);

        public uint U32(ReadOnlySpan<byte> bytes, int at) =>
            reader.LittleEndian
                ? BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..])
                : BinaryPrimitives.ReadUInt32BigEndian(bytes[at..]);
    }
}
