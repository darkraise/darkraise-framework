// Origin: https://www.libraw.org LibRaw/src/decoders/crx.cpp (crxDecodeLine, crxDecodeTopLine and their Rounded and NoRefPrevLine forms)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2018-2019 Alexey Danilchenko, 2019 Alex Tutubalin, LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

internal static partial class CrxDecoder
{
    /// <summary>
    /// Decodes a band line by line. A line lies behind one more sample on its left and before one more on its right, so that
    /// a prediction needs no case for the edges.
    /// </summary>
    private sealed class LineDecoder(BitStream stream)
    {
        private const int Margins = 2;
        private const int MostShift = 15;

        private byte[] _buffer = [];
        private int _above;
        private int _line;
        private int _shifts;
        private int _width;
        private int _height;
        private int _y;
        private int _rounding;
        private int _roundingBits;
        private bool _usesLineAbove;
        private int _shift;
        private int _run;

        /// <summary>The line that comes next.</summary>
        public int Y => _y;

        /// <summary>The integers a band of a width needs.</summary>
        public static int Space(int width) => 3 * width + 2 * Margins;

        /// <param name="buffer">Where the lines lie.</param>
        /// <param name="start">The first of <see cref="Space"/> integers there.</param>
        /// <param name="width">The samples of a line, at least 2.</param>
        /// <param name="height">The lines.</param>
        /// <param name="usesLineAbove">Whether a sample is predicted from the line above; if not, only its shift is.</param>
        /// <param name="rounding">0, or half the step between the values a sample may have.</param>
        public void Start(byte[] buffer, int start, int width, int height, bool usesLineAbove, int rounding)
        {
            _buffer = buffer;
            _above = start;
            _line = start + width + Margins;
            _shifts = _line + width + Margins;
            _width = width;
            _height = height;
            _y = 0;
            _usesLineAbove = usesLineAbove;
            _rounding = rounding;
            _roundingBits = 1;
            while (rounding >> _roundingBits != 0)
                _roundingBits++;
            _shift = 0;
            _run = 0;
            Samples.Slice(start, Space(width)).Clear();
        }

        /// <summary>The next line. It is changed by the one after the next.</summary>
        public ReadOnlySpan<int> Next()
        {
            if (_y == _height)
                throw new InvalidOperationException("The band has no more lines.");

            (_above, _line) = (_line, _above);
            if (_usesLineAbove)
            {
                if (_y == 0)
                    ReadFirst();
                else if (_rounding == 0)
                    ReadPredicted();
                else
                    ReadRounded();
            }
            else if (_y == 0)
            {
                ReadFirstCoefficients();
            }
            else
            {
                ReadCoefficients();
            }

            _y++;
            return Samples.Slice(_line + 1, _width);
        }

        private Span<int> Samples => MemoryMarshal.Cast<byte, int>(_buffer.AsSpan());

        private ref int At(int place) => ref Samples[place];

        private void ReadFirst()
        {
            var bits = new BitStream.Bits(stream);
            Span<int> line = Samples.Slice(_line, _width + Margins);
            int shift = _shift;
            int run = _run;
            line[0] = 0;
            int x = 0;
            for (; x < _width - 1; x++)
            {
                int left = line[x];
                if (Magnitude(left) <= _rounding)
                {
                    int count = bits.ReadRun(_width - x, ref run);
                    line.Slice(x + 1, count).Fill(left);
                    x += count;
                    if (x == _width)
                        break;
                    left = 0;
                }

                uint code = bits.ReadCode(shift);
                line[x + 1] = left + Unrounded(Signed(code));
                shift = NextShift(shift, (int)code, MostShift);
            }

            if (x == _width - 1)
            {
                uint code = bits.ReadCode(shift);
                line[x + 1] = (_rounding == 0 ? line[x] : 0) + Unrounded(Signed(code));
                shift = NextShift(shift, (int)code, MostShift);
            }

            line[_width + 1] = line[_width] + 1;
            _shift = shift;
            _run = run;
            bits.Save();
        }

        private int Unrounded(int value) => _rounding == 0 ? value : _rounding * 2 * value + (value >> 31);

        private void ReadPredicted()
        {
            var bits = new BitStream.Bits(stream);
            ref int above = ref At(_above);
            ref int line = ref At(_line);
            ref int lastButOne = ref Unsafe.Add(ref line, _width - 1);
            int shift = _shift;
            int left = Unsafe.Add(ref above, 1);
            line = left;

            // `above` and `line` stand on the sample left of the one that comes.
            while (Unsafe.IsAddressLessThan(ref line, ref lastButOne))
            {
                int here = Unsafe.Add(ref above, 1);
                int right = Unsafe.Add(ref above, 2);
                int prediction;
                if (left != here || left != right)
                {
                    prediction = Predict(left, here, above);
                }
                else
                {
                    bits.Save();
                    int length = (int)(Unsafe.ByteOffset(ref line, ref lastButOne) / sizeof(int)) + 1;
                    int count = ReadRun(length);
                    bits = new BitStream.Bits(stream);
                    MemoryMarshal.CreateSpan(ref Unsafe.Add(ref line, 1), count).Fill(left);
                    line = ref Unsafe.Add(ref line, count);
                    above = ref Unsafe.Add(ref above, count);
                    if (count >= length - 1)
                    {
                        if (count == length - 1)
                        {
                            uint last = bits.ReadCode(shift);
                            Unsafe.Add(ref line, 1) = Unsafe.Add(ref above, 1) + Signed(last);
                            shift = NextShift(shift, (int)last, MostShift);
                            line = ref Unsafe.Add(ref line, 1);
                        }

                        break;
                    }

                    prediction = here = Unsafe.Add(ref above, 1);
                    right = Unsafe.Add(ref above, 2);
                }

                uint code = bits.ReadCode(shift);
                left = prediction + Signed(code);
                line = ref Unsafe.Add(ref line, 1);
                above = ref Unsafe.Add(ref above, 1);
                line = left;
                shift = NextShift(shift, (int)((code + (uint)Magnitude((right - here) << 1)) >> 1), MostShift);
            }

            if (Unsafe.AreSame(ref line, ref lastButOne))
            {
                uint code = bits.ReadCode(shift);
                line = ref Unsafe.Add(ref line, 1);
                line = Predict(left, Unsafe.Add(ref above, 1), above) + Signed(code);
                shift = NextShift(shift, (int)code, MostShift);
            }

            Unsafe.Add(ref line, 1) = line + 1;
            _shift = shift;
            bits.Save();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private int ReadRun(int length)
        {
            var bits = new BitStream.Bits(stream);
            int run = bits.ReadRun(length, ref _run);
            bits.Save();
            return run;
        }

        // The middle one of the left, the upper, and the left one changed as the line above changes here. Which of them it is
        // follows the picture's noise, so there is no branch to be guessed wrong.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Predict(int left, int above, int aboveLeft)
        {
            int difference = above - left;
            int negative = difference & (difference >> 31);
            int low = left + negative;
            int high = above - negative;
            int change = left - aboveLeft + above;
            change = high + ((change - high) & ((change - high) >> 31));
            return low + ((change - low) & ~((change - low) >> 31));
        }

        private void ReadRounded()
        {
            var bits = new BitStream.Bits(stream);
            Span<int> above = Samples.Slice(_above, _width + Margins);
            Span<int> line = Samples.Slice(_line, _width + Margins);
            int run = _run;
            above[0] = above[1];
            line[0] = above[1];
            bool isSteep = false;
            int x = 0;
            while (x < _width - 1)
            {
                if (Magnitude(above[x + 2] - above[x + 1]) > _rounding)
                {
                    isSteep = true;
                }
                else if (isSteep || Magnitude(above[x] - line[x]) > _rounding)
                {
                    isSteep = false;
                }
                else
                {
                    int count = bits.ReadRun(_width - x, ref run);
                    line.Slice(x + 1, count).Fill(line[x]);
                    x += count;
                    if (x == _width)
                        break;
                    ReadRoundedSample(ref bits, above, line, x, above[x + 1], x < _width - 1);
                    x++;
                    isSteep = x < _width && Magnitude(above[x + 1] - above[x]) > _rounding;
                    continue;
                }

                ReadRoundedSample(ref bits, above, line, x, Predict(line[x], above[x + 1], above[x]), true);
                x++;
            }

            if (x == _width - 1)
                ReadRoundedSample(ref bits, above, line, x, Predict(line[x], above[x + 1], above[x]), false);

            line[_width + 1] = line[_width] + 1;
            _run = run;
            bits.Save();
        }

        private void ReadRoundedSample(
            ref BitStream.Bits bits,
            ReadOnlySpan<int> above,
            Span<int> line,
            int x,
            int prediction,
            bool looksAhead
        )
        {
            uint code = bits.ReadCode(_shift);
            line[x + 1] = Unrounded(Signed(code)) + prediction;
            if (looksAhead)
            {
                int here = above[x + 1];
                int right = above[x + 2];
                int change = right > here ? right - here + _rounding - 1 : here - right + _rounding;
                code = (code + 2 * (uint)Magnitude(change >> _roundingBits)) >> 1;
            }

            _shift = NextShift(_shift, (int)code, MostShift);
        }

        private void ReadFirstCoefficients()
        {
            var bits = new BitStream.Bits(stream);
            Span<int> line = Samples.Slice(_line, _width + Margins);
            Span<int> shifts = Samples.Slice(_shifts, _width);
            int shift = _shift;
            int run = _run;
            line[0] = 0;
            int x = 0;
            for (; x < _width; x++)
            {
                // Behind a run, whose length was free, the next one is not zero.
                uint notZero = 0;
                if (line[x] == 0 && x < _width - 1)
                {
                    int count = bits.ReadRun(_width - x, ref run);
                    line.Slice(x + 1, count).Clear();
                    shifts.Slice(x, count).Clear();
                    x += count;
                    if (x == _width)
                        break;
                    notZero = 1;
                }

                uint code = bits.ReadCode(shift);
                line[x + 1] = Signed(code + notZero);
                shift = NextShift(shift, (int)code, MostShift);
                shifts[x] = shift;
            }

            line[_width + 1] = 0;
            _shift = shift;
            _run = run;
            bits.Save();
        }

        private void ReadCoefficients()
        {
            var bits = new BitStream.Bits(stream);
            ref int above = ref At(_above);
            ref int line = ref At(_line);
            ref int shifts = ref At(_shifts);
            ref int lastButOne = ref Unsafe.Add(ref line, _width - 1);
            int shift = _shift;
            int run = _run;
            int left = 0;

            // `above` and `line` stand on the sample left of the one that comes, `shifts` on its own.
            while (Unsafe.IsAddressLessThan(ref line, ref lastButOne))
            {
                uint notZero = 0;
                if ((Unsafe.Add(ref above, 2) | Unsafe.Add(ref above, 1) | left) == 0)
                {
                    int length = (int)(Unsafe.ByteOffset(ref line, ref lastButOne) / sizeof(int)) + 1;
                    int count = bits.ReadRun(length, ref run);
                    if (count > 0)
                    {
                        MemoryMarshal.CreateSpan(ref Unsafe.Add(ref line, 1), count).Clear();
                        MemoryMarshal.CreateSpan(ref shifts, count).Clear();
                        line = ref Unsafe.Add(ref line, count);
                        above = ref Unsafe.Add(ref above, count);
                        shifts = ref Unsafe.Add(ref shifts, count);
                        if (count >= length - 1)
                        {
                            if (count == length - 1)
                            {
                                uint last = bits.ReadCode(shift);
                                line = ref Unsafe.Add(ref line, 1);
                                line = Signed(last + 1);
                                shift = NextShift(shift, (int)last, MostShift);
                                shifts = shift;
                            }

                            break;
                        }
                    }

                    notZero = 1;
                }

                uint code = bits.ReadCode(shift);
                left = Signed(code + notZero);
                shift = NextShift(shift, (int)code);
                shift = Unsafe.Add(ref shifts, 1) - shift <= 1 ? Math.Min(shift, MostShift) : shift + 1;
                shifts = shift;
                line = ref Unsafe.Add(ref line, 1);
                above = ref Unsafe.Add(ref above, 1);
                shifts = ref Unsafe.Add(ref shifts, 1);
                line = left;
            }

            if (Unsafe.AreSame(ref line, ref lastButOne))
            {
                uint code = bits.ReadCode(shift);
                Unsafe.Add(ref line, 1) = Signed(code);
                shift = NextShift(shift, (int)code, MostShift);
                shifts = shift;
            }

            _shift = shift;
            _run = run;
            bits.Save();
        }
    }
}
