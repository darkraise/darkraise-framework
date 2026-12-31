// Origin: https://www.libraw.org LibRaw/src/decoders/fuji_compressed.cpp (fuji_decode_strip, xtrans_decode_block, fuji_bayer_decode_block)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2016-2019 Alexey Danilchenko and 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

/// <summary>
/// Decodes stripes of a compressed RAF stream, one after the other. A group of six rows is taken apart into lines of one colour,
/// three red, six green and three blue, which are coded in six passes of two lines each, predicted from the lines above.
/// </summary>
internal sealed unsafe class FujifilmCompressedStripe : IDisposable
{
    // The lines kept, those of a colour together: the last two of the group before, then the group's own.
    private const int Red = 0;
    private const int Green = 5;
    private const int Blue = 13;
    private const int Lines = 18;
    private const int Before = 2;

    // Contexts of the levels of a row: 41 of its own, then 5 for each of the three finer sets of a lossy stream.
    private const int Contexts = 41;
    private const int FineSets = 3;
    private const int FineContexts = 5;
    private const int ContextsPerPhase = Contexts + FineSets * FineContexts;
    private const int Phases = 3;

    // Even columns, by their number halved: which of them are only predicted.
    private const int None = 0;
    private const int EvenPairs = 1;
    private const int OddPairs = 2;
    private const int All = EvenPairs | OddPairs;

    private static int ContextBytes => 2 * Phases * ContextsPerPhase * sizeof(Context);

    private readonly FujifilmCompressed _file;
    private readonly IByteSource _source;
    private readonly RawFrame _frame;

    // For each row of a group and column of the pattern's period: the line, and the place in it.
    private readonly int[] _lineOf;
    private readonly int _period;

    // Columns of a line; it is stored with one more on each side.
    private readonly int _width;
    private readonly int _max;
    private readonly byte[] _window;
    private readonly byte[] _lines;
    private readonly byte[] _classes;
    private readonly byte[] _contexts;

    public FujifilmCompressedStripe(FujifilmCompressed file, IByteSource source, RawMosaic mosaic, RawFrame frame)
    {
        _file = file;
        _source = source;
        _frame = frame;
        _period = mosaic.Columns;
        _width = LineWidth(file);
        _max = (1 << file.Bits) - 1;
        _lineOf = new int[FujifilmCompressed.RowsPerGroup * _period];
        for (int i = 0; i < _lineOf.Length; i++)
        {
            int row = i / _period;
            _lineOf[i] = mosaic.ColorAt(i % _period, row) switch
            {
                0 => Red + Before + row / 2,
                1 => Green + Before + row,
                _ => Blue + Before + row / 2,
            };
        }

        _window = CodecBuffers.Rent(WindowBits.WindowBytes);
        _lines = CodecBuffers.Rent(LineBytes(file));
        _classes = CodecBuffers.Rent(ClassBytes(file));
        _contexts = CodecBuffers.Rent(ContextBytes);
    }

    /// <summary>The bytes that one of them rents.</summary>
    public static long HeldBytes(FujifilmCompressed file) =>
        WindowBits.WindowBytes + LineBytes(file) + ClassBytes(file) + ContextBytes;

    public void Dispose()
    {
        CodecBuffers.Return(_window);
        CodecBuffers.Return(_lines);
        CodecBuffers.Return(_classes);
        CodecBuffers.Return(_contexts);
    }

    /// <summary>Writes a stripe's columns of the frame; false when the run has stopped.</summary>
    /// <exception cref="MalformedFileException">The stripe is damaged.</exception>
    public bool Decode(int index, BandRunner runner)
    {
        (long start, long length) = _file.Stripe(index);
        fixed (
            byte* window = _window,
                lineBytes = _lines,
                classBytes = _classes,
                contextBytes = _contexts
        )
        {
            new Span<byte>(lineBytes, Lines * (_width + 2) * sizeof(ushort)).Clear();
            var bits = new WindowBits(_source, start, length, window);
            FujifilmCompressedLevels* levels = stackalloc FujifilmCompressedLevels[1 + FineSets];
            var group = new Group((ushort*)lineBytes, levels, (Context*)contextBytes);
            int classCount = FujifilmCompressedLevels.ClassCount(_file.Bits);
            var classes = (sbyte*)classBytes;
            for (int set = 0; set < FineSets && !_file.IsLossless; set++)
            {
                const int FineWeight = 3;
                levels[1 + set] = FujifilmCompressedLevels.Create(_file.Bits, set, FineWeight, classes + (1 + set) * classCount);
                Reset(group.Contexts, Contexts + set * FineContexts, FineContexts, levels[1 + set].Count);
            }

            int before = -1;
            for (int y = 0; y < _file.Groups; y++)
            {
                if (!runner.Continue())
                    return false;

                int step = _file.Step(index, y);
                if (step != before)
                {
                    const int Weight = 9;
                    levels[0] = FujifilmCompressedLevels.Create(_file.Bits, step, Weight, classes);
                    Reset(group.Contexts, 0, Contexts, levels[0].Count);
                    before = step;
                }

                DecodeGroup(ref bits, ref group);
                if (group.Damage < 0 || !bits.IsWithinRange)
                    throw new MalformedFileException($"Stripe {index} of the compressed RAF samples is damaged.");

                Store(group.Lines, index, y);
                Advance(group.Lines);
            }
        }

        return true;
    }

    private static int LineWidth(FujifilmCompressed file) =>
        file.IsXTrans ? FujifilmCompressed.StripeWidth * 2 / 3 : FujifilmCompressed.StripeWidth / 2;

    private static int LineBytes(FujifilmCompressed file) => Lines * (LineWidth(file) + 2) * sizeof(ushort);

    private static int ClassBytes(FujifilmCompressed file) => (1 + FineSets) * FujifilmCompressedLevels.ClassCount(file.Bits);

    private static void Reset(Context* contexts, int first, int count, int levels)
    {
        var fresh = new Context { Sum = Math.Max(2, (levels + 0x20) >> 6), Count = 1 };
        for (int phase = 0; phase < 2 * Phases; phase++)
            new Span<Context>(contexts + phase * ContextsPerPhase + first, count).Fill(fresh);
    }

    private void DecodeGroup(ref WindowBits bits, ref Group group)
    {
        // An X-Trans sensor has fewer red and blue places than the lines have columns; those between are predicted.
        bool isXTrans = _file.IsXTrans;
        const int R = Red + Before;
        const int G = Green + Before;
        const int B = Blue + Before;
        Pass(ref bits, ref group, R, G, 0, isXTrans ? All : None, None);
        Pass(ref bits, ref group, G + 1, B, 1, None, isXTrans ? All : None);
        Pass(ref bits, ref group, R + 1, G + 2, 2, isXTrans ? EvenPairs : None, isXTrans ? All : None);
        Pass(ref bits, ref group, G + 3, B + 1, 0, None, isXTrans ? OddPairs : None);
        Pass(ref bits, ref group, R + 2, G + 4, 1, isXTrans ? OddPairs : None, None);
        Pass(ref bits, ref group, G + 5, B + 2, 2, isXTrans ? All : None, isXTrans ? EvenPairs : None);
    }

    // Two lines at once: the even columns run ahead of the odd ones, which are predicted from both their neighbours.
    private void Pass(
        ref WindowBits bits,
        ref Group group,
        int first,
        int second,
        int phase,
        int firstPredicted,
        int secondPredicted
    )
    {
        const int Lead = 8;
        int stride = _width + 2;
        ushort* a = group.Lines + first * stride + 1;
        ushort* b = group.Lines + second * stride + 1;
        Context* evens = group.Contexts + phase * ContextsPerPhase;
        Context* odds = group.Contexts + (Phases + phase) * ContextsPerPhase;

        // Beside its ends a line has those of the line above.
        Extend(a, stride);
        Extend(b, stride);
        int odd = 1;
        for (int even = 0; odd < _width; )
        {
            if (even < _width)
            {
                int pair = 1 << (even >> 1 & 1);
                if ((firstPredicted & pair) != 0)
                    a[even] = (ushort)PredictEven(a + even, stride);
                else
                    DecodeEven(ref bits, ref group, a + even, evens);
                if ((secondPredicted & pair) != 0)
                    b[even] = (ushort)PredictEven(b + even, stride);
                else
                    DecodeEven(ref bits, ref group, b + even, evens);
                even += 2;
            }

            if (even > Lead)
            {
                DecodeOdd(ref bits, ref group, a + odd, odds);
                DecodeOdd(ref bits, ref group, b + odd, odds);
                odd += 2;
            }
        }
    }

    private void Extend(ushort* line, int stride)
    {
        line[-1] = line[-stride];
        line[_width] = line[_width - 1 - stride];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int PredictEven(ushort* place, int stride)
    {
        int above = place[-stride];
        int left = place[-stride - 1];
        int right = place[-stride + 1];
        int higher = place[-2 * stride];
        return PredictEven(above, left, right, higher, Math.Abs(left - above), Math.Abs(higher - above), Math.Abs(right - above));
    }

    // Of the three neighbours the one farthest from the sample above is left out.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int PredictEven(int above, int left, int right, int higher, int toLeft, int toHigher, int toRight)
    {
        int sum =
            toLeft > toHigher && toLeft > toRight ? higher + right
            : toRight > toLeft && toRight > toHigher ? higher + left
            : right + left;
        return (sum + 2 * above) >> 2;
    }

    private void DecodeEven(ref WindowBits bits, ref Group group, ushort* place, Context* contexts)
    {
        int stride = _width + 2;
        int above = place[-stride];
        int left = place[-stride - 1];
        int right = place[-stride + 1];
        int higher = place[-2 * stride];
        int toLeft = Math.Abs(left - above);
        int toHigher = Math.Abs(higher - above);
        int predicted = PredictEven(above, left, right, higher, toLeft, toHigher, Math.Abs(right - above));
        FujifilmCompressedLevels* levels = Choose(ref group, toHigher + toLeft, ref contexts);
        *place = Next(ref bits, ref group, levels, contexts, above - higher, left - above, predicted);
    }

    private void DecodeOdd(ref WindowBits bits, ref Group group, ushort* place, Context* contexts)
    {
        int stride = _width + 2;
        int before = place[-1];
        int after = place[1];
        int above = place[-stride];
        int left = place[-stride - 1];
        int right = place[-stride + 1];
        int predicted =
            (above > left && above > right) || (above < left && above < right)
                ? (after + before + 2 * above) >> 2
                : (before + after) >> 1;
        FujifilmCompressedLevels* levels = Choose(ref group, Math.Abs(above - left) + Math.Abs(left - before), ref contexts);
        *place = Next(ref bits, ref group, levels, contexts, above - left, left - before, predicted);
    }

    // Where a lossy stream's picture is flat its levels are finer: as they are up to a spread of 5, then up to 6 and to 7, but
    // never coarser than the group's own.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static FujifilmCompressedLevels* Choose(ref Group group, int spread, ref Context* contexts)
    {
        const int FlatSpread = 5;
        int step = group.Levels->Step;
        if (step == 0 || spread >= FlatSpread + Math.Min(step, FineSets))
            return group.Levels;

        int set = Math.Max(spread - FlatSpread, 0);
        contexts += Contexts + set * FineContexts;
        return group.Levels + 1 + set;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ushort Next(
        ref WindowBits bits,
        ref Group group,
        FujifilmCompressedLevels* levels,
        Context* contexts,
        int firstGradient,
        int secondGradient,
        int predicted
    )
    {
        const int MostCounted = 0x40;
        int gradient = levels->Weight * levels->Classes[firstGradient] + levels->Classes[secondGradient];
        Context* context = contexts + Math.Abs(gradient);
        int code = bits.Unary();
        if (code < levels->Escape)
        {
            int low = context->LowBits();
            code = (code << low) + bits.Read(low);
        }
        else
        {
            code = bits.Read(levels->Bits) + 1;
        }

        group.Damage |= levels->Count - 1 - code;
        int level = (code & 1) != 0 ? -1 - (code >> 1) : code >> 1;
        context->Sum += Math.Abs(level);
        if (context->Count == MostCounted)
        {
            context->Sum >>= 1;
            context->Count >>= 1;
        }

        context->Count++;

        int step = levels->Step;
        int distance = 2 * step + 1;
        int value = gradient < 0 ? predicted - level * distance : predicted + level * distance;
        if (value < -step)
            value += levels->Count * distance;
        else if (value > step + _max)
            value -= levels->Count * distance;
        return (ushort)Math.Clamp(value, 0, _max);
    }

    // Six columns of an X-Trans line lie in four places, some of them twice, because no two rows have the same colours.
    private static ReadOnlySpan<byte> XTransPlaces => [0, 1, 1, 2, 3, 3];

    private static ReadOnlySpan<byte> BayerPlaces => [0, 0];

    private void Store(ushort* lines, int index, int group)
    {
        int left = index * FujifilmCompressed.StripeWidth;
        int width = Math.Min(FujifilmCompressed.StripeWidth, _frame.Width - left);
        int stride = _width + 2;
        ReadOnlySpan<byte> places = _file.IsXTrans ? XTransPlaces : BayerPlaces;
        int placesPerPeriod = _width * _period / FujifilmCompressed.StripeWidth;
        for (int row = 0; row < FujifilmCompressed.RowsPerGroup; row++)
        {
            Span<ushort> target = _frame.Row(group * FujifilmCompressed.RowsPerGroup + row).Slice(left, width);
            for (int column = 0; column < _period; column++)
            {
                ushort* from = lines + _lineOf[row * _period + column] * stride + 1 + places[column];
                for (int x = column; x < target.Length; x += _period, from += placesPerPeriod)
                    target[x] = *from;
            }
        }
    }

    // The last two lines of each colour become those before the next group, whose own start out empty.
    private void Advance(ushort* lines)
    {
        Advance(lines, Red, 3);
        Advance(lines, Green, 6);
        Advance(lines, Blue, 3);
    }

    private void Advance(ushort* lines, int color, int count)
    {
        int stride = _width + 2;
        ushort* first = lines + color * stride;
        new ReadOnlySpan<ushort>(first + count * stride, Before * stride).CopyTo(new Span<ushort>(first, Before * stride));
        new Span<ushort>(first + Before * stride, count * stride).Clear();
    }

    /// <summary>What the levels of one context were so far: their sum over their count tells how many low bits come next.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Context
    {
        public int Sum;
        public int Count;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly int LowBits()
        {
            const int Most = 15;
            if (Count >= Sum)
                return 0;

            int bits = BitOperations.LeadingZeroCount((uint)Count) - BitOperations.LeadingZeroCount((uint)Sum);
            if (Count << bits < Sum)
                bits++;
            return Math.Min(bits, Most);
        }
    }

    private struct Group(ushort* lines, FujifilmCompressedLevels* levels, Context* contexts)
    {
        public readonly ushort* Lines = lines;
        public readonly FujifilmCompressedLevels* Levels = levels;
        public readonly Context* Contexts = contexts;

        // Negative once a level was past the last one.
        public int Damage;
    }
}
