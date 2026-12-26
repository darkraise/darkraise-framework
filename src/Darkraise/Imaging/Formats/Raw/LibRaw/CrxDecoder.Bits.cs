// Origin: https://www.libraw.org LibRaw/src/decoders/crx.cpp (crxFillBuffer, crxBitstreamGetZeros, crxBitstreamGetBits, crxPredictKParameter)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2018-2019 Alexey Danilchenko, 2019 Alex Tutubalin, LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

internal static partial class CrxDecoder
{
    private const int WindowBytes = 32 * 1024;

    // For the next code: how many of its low bits come as they are. It follows the size of the last ones.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int NextShift(int shift, int code, int most = int.MaxValue)
    {
        int scaled = code >> shift;
        int next = shift - (code < 1 << shift >> 1 ? 1 : 0) + (scaled > 2 ? 1 : 0) + (scaled > 5 ? 1 : 0);
        return next < most ? next : most;
    }

    // Codes alternate between numbers that are not negative and negative ones: 0, -1, 1, -2, 2.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Signed(uint code) => -(int)(code & 1) ^ (int)(code >> 1);

    // Not Math.Abs, which throws for the smallest number, and a damaged stream reaches it.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Magnitude(int value) => (value ^ (value >> 31)) - (value >> 31);

    /// <summary>One range of the file behind a window. A decoder works on a <see cref="Bits"/> of it and saves that.</summary>
    private sealed class BitStream(IByteSource source, byte[] buffer, int start)
    {
        // Past its range a stream gives this many zero bytes, some of which are only looked at, and then fails.
        // CheckRange tells whether any was taken.
        private const int Overrun = 24;

        private long _next;
        private long _remaining;
        private int _end;
        private bool _isPadded;
        private int _at;
        private int _last;
        private int _count;
        private ulong _bits;

        public void Open(long offset, long length)
        {
            _next = offset;
            _remaining = length;
            _end = 0;
            _isPadded = false;
            _count = 0;
            _bits = 0;
            Refill(0);
            _at = 0;
        }

        /// <summary>Refuses a range that ended before the bits taken from it; the zeros behind it have stood in for them.</summary>
        /// <exception cref="MalformedFileException">The range is too short.</exception>
        public void CheckRange()
        {
            if (_isPadded && (long)_at * 8 - _count > (long)(_end - Overrun) * 8)
                throw TooShort();
        }

        private static MalformedFileException TooShort() => new("A CRX band or quantiser table ends before its picture.");

        // Moves what follows `at` to the window's start and reads on.
        private void Refill(int at)
        {
            if (_isPadded)
                throw TooShort();

            Span<byte> window = buffer.AsSpan(start, WindowBytes);
            int held = _end - at;
            window[at.._end].CopyTo(window);
            int wanted = (int)Math.Min(_remaining, WindowBytes - Overrun - held);
            if (source.ReadAt(_next, window.Slice(held, wanted)) < wanted)
                throw new MalformedFileException("The file ends inside a CRX band.");
            _next += wanted;
            _remaining -= wanted;
            _end = held + wanted;
            if (_remaining == 0)
            {
                window.Slice(_end, Overrun).Clear();
                _end += Overrun;
                _isPadded = true;
            }

            _last = _end - sizeof(ulong);
        }

        // A code whose size is `escapeBits`, behind a run of zeros of any length.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private uint ReadEscaped(int escapeBits)
        {
            var bits = new Bits(this);
            bits.SkipZeros();
            uint code = bits.Read(escapeBits);
            bits.Save();
            return code;
        }

        /// <summary>The place in a <see cref="BitStream"/>, held by a method that reads much; <see cref="Save"/> gives it back.</summary>
        public ref struct Bits
        {
            private readonly BitStream _stream;
            private ref byte _next;
            private ref byte _last;

            // The bits held, the next one highest. Below them lie the first bits of the byte at _next, which is taken next.
            private int _count;
            private ulong _bits;

            public Bits(BitStream stream)
            {
                _stream = stream;
                _next = ref stream.Data(stream._at);
                _last = ref stream.Data(stream._last);
                _count = stream._count;
                _bits = stream._bits;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public readonly void Save()
            {
                _stream._at = (int)Unsafe.ByteOffset(ref _stream.Data(0), ref _next);
                _stream._count = _count;
                _stream._bits = _bits;
            }

            /// <summary>The next code: a run of zeros, a one and `shift` bits; behind a longer run it lies as it is.</summary>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public uint ReadCode(int shift, int longestRun = 40, int escapeBits = 21)
            {
                Fill();
                int zeros = BitOperations.LeadingZeroCount(_bits);
                if (zeros > longestRun)
                {
                    Save();
                    uint escaped = _stream.ReadEscaped(escapeBits);
                    this = new Bits(_stream);
                    return escaped;
                }

                // The one is taken with the bits behind it, and counts for a zero more.
                ulong rest = _bits << zeros;
                _bits = rest << shift << 1;
                _count -= zeros + shift + 1;
                return (uint)((zeros - 1) << shift) + (uint)(rest >> (63 - shift));
            }

            /// <summary>The next 0-32 bits.</summary>
            public uint Read(int count)
            {
                Fill();
                uint value = (uint)(_bits >> 1 >> (63 - count));
                _bits <<= count;
                _count -= count;
                return value;
            }

            /// <summary>
            /// How often the last value comes again within the <paramref name="length"/> samples left. The step a run grows
            /// by is <paramref name="state"/>'s.
            /// </summary>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public int ReadRun(int length, ref int state)
            {
                // A run takes at most 49 bits: the last step is longer than any line.
                Fill();
                if ((long)_bits >= 0)
                {
                    _bits <<= 1;
                    _count--;
                    return 0;
                }

                int steps = BitOperations.LeadingZeroCount(~_bits) - 1;
                int run = 1;
                int taken = 0;
                int step = state;
                while (taken < steps)
                {
                    taken++;
                    run += 1 << StepBits[step];
                    if (run > length)
                        break;
                    step = Math.Min(step + 1, StepBits.Length - 1);
                    if (run == length)
                        break;
                }

                if (run < length)
                {
                    // Behind the ones a zero, then what the run has beyond its steps.
                    int count = StepBits[step];
                    ulong rest = _bits << (steps + 2);
                    run += (int)(rest >> 1 >> (63 - count));
                    if (run > length)
                        ThrowLongRun();
                    taken += 1 + count;
                    step = Math.Max(step - 1, 0);
                }

                _bits = _bits << taken << 1;
                _count -= taken + 1;
                state = step;
                return Math.Min(run, length);
            }

            // Drops the zeros in front and the one behind them.
            public void SkipZeros()
            {
                int zeros;
                while ((zeros = BitOperations.LeadingZeroCount(_bits)) >= _count)
                {
                    _bits <<= _count;
                    _count = 0;
                    Fill();
                }

                _bits = _bits << zeros << 1;
                _count -= zeros + 1;
            }

            // Afterwards at least 56 bits are held.
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private void Fill()
            {
                if (Unsafe.IsAddressGreaterThan(ref _next, ref _last))
                    Refill();
                ReadOnlySpan<byte> next = MemoryMarshal.CreateReadOnlySpan(ref _next, sizeof(ulong));
                _bits |= BinaryPrimitives.ReadUInt64BigEndian(next) >> _count;
                _next = ref Unsafe.Add(ref _next, (63 - _count) >> 3);
                _count |= 56;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private void Refill()
            {
                _stream.Refill((int)Unsafe.ByteOffset(ref _stream.Data(0), ref _next));
                _next = ref _stream.Data(0);
                _last = ref _stream.Data(_stream._last);
            }

            // The logarithm of what a state's step adds to a run.
            private static ReadOnlySpan<byte> StepBits =>
                [0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 9, 10, 11, 12, 13, 14, 15];

            private static void ThrowLongRun() =>
                throw new MalformedFileException("A run in a CRX band is longer than its line.");
        }

        private ref byte Data(int at) => ref buffer[start + at];
    }
}
