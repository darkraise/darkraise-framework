// Origin: https://www.libraw.org LibRaw/src/decoders/olympus14.cpp (checkhdr, oly_code, olympus_load_raw) and metadata/olympus.cpp (parseOlympus_ImageProcessing)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Numerics;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

/// <summary>
/// Olympus's and OM System's compressed samples of any depth, by the numbers the camera gives its coder. Each sample is
/// predicted from those two places before and above it; how many of its bits come whole follows from the ones before it. The
/// stream is one piece, for one thread.
/// </summary>
/// <param name="imageProcessing">Directory 0x2040 of the maker note. A number it lacks is 0.</param>
internal sealed unsafe class Olympus14(MakerNote imageProcessing)
{
    // The most low bits a code may have: a long code states its high bits in as many as are left of these.
    private const int MostLowBits = 15;
    private const int MostRead = 16;

    private readonly int _storedLowBits = Number(imageProcessing, 0x640, MostRead);
    private readonly int _flatLimit = 1 << (Number(imageProcessing, 0x641) & 0x1F);
    private readonly int _start = Number(imageProcessing, 0x642);
    private readonly int _fineBits = Number(imageProcessing, 0x643, MostRead);
    private readonly int _biasShift = Number(imageProcessing, 0x644);
    private readonly int _quietLimit = 1 << (Number(imageProcessing, 0x645) & 0x1F);
    private readonly int _longRun = Number(imageProcessing, 0x646);
    private readonly (int Base, int Offset) _quiet = (Number(imageProcessing, 0x647), Number(imageProcessing, 0x648));
    private readonly (int Base, int Offset) _busy = (Number(imageProcessing, 0x649), Number(imageProcessing, 0x650));
    private readonly int _mostLowBits = Number(imageProcessing, 0x651, MostLowBits);
    private readonly int _longCode = Math.Max(Number(imageProcessing, 0x652), 1);
    private readonly int _headBytes = Number(imageProcessing, 0x653);

    /// <summary>Fills the frame.</summary>
    /// <exception cref="MalformedFileException">The stream is damaged or not of the numbers the file states.</exception>
    /// <exception cref="ImageLimitExceededException">The stream is longer than MaxInputBytes.</exception>
    public void Decode(IByteSource source, RawStream stream, RawFrame frame, RawDecodeContext context)
    {
        if (stream.Length > context.Limits.MaxInputBytes)
        {
            throw new ImageLimitExceededException(
                $"The raw samples take {stream.Length} bytes; a decode may read {context.Limits.MaxInputBytes}."
            );
        }

        int head = CheckHead(source, stream);
        byte[] window = CodecBuffers.Rent(WindowBits.WindowBytes);
        try
        {
            fixed (byte* pinned = window)
            {
                var bits = new WindowBits(source, stream.Offset + head, stream.Length - head, pinned);
                var state = new State();
                for (int y = 0; y < frame.Height; y++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    DecodeRow(ref bits, ref state, frame.Row(y), y < 2 ? default : frame.Row(y - 2));
                    if (!bits.IsWithinRange)
                        throw new MalformedFileException($"The Olympus samples end before row {y} does.");
                }
            }
        }
        finally
        {
            CodecBuffers.Return(window);
        }
    }

    // The stream starts with the number 1 in as many bytes as the camera states, and two zeros.
    private int CheckHead(IByteSource source, RawStream stream)
    {
        const int Zeros = 2;
        int length = _headBytes + Zeros;
        int seen = Math.Min(length, sizeof(ulong) + Zeros);
        Span<byte> bytes = stackalloc byte[sizeof(ulong) + Zeros];
        bytes.Clear();
        if (
            _headBytes == 0
            || length > stream.Length
            || source.ReadAt(stream.Offset + length - seen, bytes[^seen..]) != seen
            || BinaryPrimitives.ReadUInt64BigEndian(bytes) != 1
            || BinaryPrimitives.ReadUInt16BigEndian(bytes[sizeof(ulong)..]) != 0
        )
        {
            throw new MalformedFileException("The Olympus samples do not start with the head their file states.");
        }

        return length;
    }

    private void DecodeRow(ref WindowBits bits, ref State state, Span<ushort> row, ReadOnlySpan<ushort> above)
    {
        for (int x = 0; x < row.Length; x++)
        {
            int older = state.OlderCode;
            state.OlderCode = state.LastCode;
            int run = x > 1 && older <= _quietLimit ? state.OlderRun + 1 : 0;
            state.OlderRun = state.LastRun;
            state.LastRun = run;

            int lowBits = _busy.Base;
            if (x > 1)
            {
                (int first, int offset) = run >= _longRun ? _quiet : _busy;
                int size = 32 - BitOperations.LeadingZeroCount((uint)(older & ushort.MaxValue));
                lowBits = first + Math.Max(size - offset, -1) + 1;
            }

            int difference = Next(ref bits, Math.Min(lowBits, _mostLowBits), out int code, out int fine, out int stored);
            state.LastCode = code;
            int bias = 0;
            if (_fineBits != 0)
            {
                int before = x < 2 ? 0 : state.OlderBias;
                if (_fineBits == 1)
                {
                    difference = fine + 2 * (before + difference);
                    bias = before + (difference >> 1);
                }
                else
                {
                    difference = fine + 4 * (before + difference);
                    bias = (difference >> 1 & ~1) + before + (difference >> 2);
                }
            }

            const int NoBias = 15;
            state.OlderBias = state.LastBias;
            state.LastBias = _biasShift == NoBias ? 0 : bias >> _biasShift;

            int left = x < 2 ? _start : state.OlderValue;
            int up = above.IsEmpty ? _start : above[x] >> _storedLowBits;
            int corner = above.IsEmpty || x < 2 ? _start : above[x - 2] >> _storedLowBits;
            state.OlderValue = state.LastValue;
            state.LastValue = difference + Predict(left, up, corner);
            row[x] = (ushort)(stored + (state.LastValue << _storedLowBits));
        }
    }

    private int Predict(int left, int up, int corner)
    {
        if (left >= up && corner >= left)
            return up;
        if (corner <= up && left >= up)
            return left;
        if (corner >= up && left < up)
            return left;
        return left < up && corner <= left ? up : Between(left, up, corner);
    }

    private int Between(int left, int up, int corner)
    {
        int slope = left - corner;
        return Magnitude(up - corner) <= _flatLimit && Magnitude(slope) <= _flatLimit ? (up + left) >> 1 : up + slope;
    }

    // Not Math.Abs, which throws for the smallest number, and a damaged stream reaches it.
    private static int Magnitude(int value) => (value ^ (value >> 31)) - (value >> 31);

    private int Next(ref WindowBits bits, int lowBits, out int code, out int fine, out int stored)
    {
        int sign = -bits.Read(1);
        fine = bits.Read(_fineBits);
        stored = bits.Read(_storedLowBits);
        int high = bits.Unary(_longCode);
        if (high == _longCode)
        {
            high = bits.Read(MostLowBits - lowBits);
            bits.Read(1);
        }

        code = bits.Read(lowBits) | high << lowBits;
        return code ^ sign;
    }

    private static int Number(MakerNote directory, ushort tag, int most = ushort.MaxValue) =>
        directory.Integers(tag) switch
        {
            [] => 0,
            [var value, ..] when value >= 0 && value <= most => (int)value,
            [var value, ..] => throw new MalformedFileException($"The Olympus file's coder has {value} in tag 0x{tag:X}."),
        };

    // Of the last two samples, the newer one first: every second one belongs to the same colour.
    private struct State
    {
        public int LastCode;
        public int OlderCode;
        public int LastRun;
        public int OlderRun;
        public int LastBias;
        public int OlderBias;
        public int LastValue;
        public int OlderValue;
    }
}
