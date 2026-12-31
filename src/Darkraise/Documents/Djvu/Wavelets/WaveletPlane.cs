// Ported from djvu-rs 0.43.0 (crate djvu-iw44), MIT License, Copyright (c) 2026 Lev Matyushkin.

using System.Runtime.CompilerServices;
using Darkraise.Documents.Djvu.Coding;

namespace Darkraise.Documents.Djvu.Wavelets;

/// <summary>
/// The brightness or one of the two colours of a wavelet picture. It is stored in blocks of 32 by 32 numbers, which are told
/// in ten bands from the coarse ones to the fine ones, a bit more exactly each time (DjVu 3 specification, appendix 1).
/// </summary>
internal sealed class WaveletPlane
{
    private const int Block = 32;
    private const byte Never = 1;
    private const byte Active = 2;
    private const byte New = 4;
    private const byte Unknown = 8;

    // Bit k of a number's place in a block is a bit of its row or its column, from the highest one on.
    private static readonly short[] s_places = CreatePlaces();

    private readonly short[][] _blocks;
    private readonly int _columns;
    private readonly int[] _coarseSteps =
    [
        0x4000,
        0x8000,
        0x8000,
        0x10000,
        0x10000,
        0x10000,
        0x10000,
        0x10000,
        0x10000,
        0x10000,
        0x10000,
        0x10000,
        0x20000,
        0x20000,
        0x20000,
        0x20000,
    ];

    private readonly int[] _steps = [0, 0x20000, 0x20000, 0x40000, 0x40000, 0x40000, 0x80000, 0x40000, 0x40000, 0x80000];
    private readonly byte[] _flags = new byte[256];
    private readonly byte[] _bucketFlags = new byte[16];
    private readonly byte[] _bucketStates = new byte[80];
    private readonly byte[] _activeStates = new byte[16];
    private byte _blockState;
    private byte _exactState;
    private int _band;

    internal WaveletPlane(int width, int height)
    {
        (Width, Height) = (width, height);
        _columns = (width + Block - 1) / Block;
        _blocks = new short[_columns * ((height + Block - 1) / Block)][];
        Array.Fill(_blocks, []);
    }

    internal int Width { get; }

    internal int Height { get; }

    // The buckets of a band; a bucket has sixteen numbers.
    private static ReadOnlySpan<byte> Buckets => [0, 1, 2, 3, 4, 8, 12, 16, 32, 48, 64];

    /// <summary>Reads the next band of all blocks.</summary>
    internal void ReadSlice(ref ZpDecoder decoder, CancellationToken cancellationToken)
    {
        if (HasBits())
        {
            for (int i = 0; i < _blocks.Length; i++)
            {
                if (i % 1024 == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                ReadBlock(ref decoder, ref _blocks[i]);
            }
        }

        _steps[_band] >>= 1;
        if (_band == 0)
        {
            foreach (ref int step in _coarseSteps.AsSpan())
                step >>= 1;
        }

        _band = (_band + 1) % _steps.Length;
    }

    /// <summary>Gives the samples, with six bits behind the point; rows from the bottom.</summary>
    /// <param name="shift">1 for half the width and height, 0 for all.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal WaveletSamples Restore(int shift, CancellationToken cancellationToken)
    {
        int side = Block >> shift,
            stride = _columns * side;
        short[] samples = new short[stride * (_blocks.Length / _columns) * side];
        for (int i = 0; i < _blocks.Length; i++)
        {
            short[] block = _blocks[i];
            int start = (i / _columns * side * stride) + (i % _columns * side),
                count = Math.Min(block.Length, side * side);
            for (int k = 0; k < count; k++)
            {
                int place = s_places[k];
                samples[start + ((place >> 5 >> shift) * stride) + ((place & 31) >> shift)] = block[k];
            }
        }

        (int width, int height) = ((Width + (1 << shift) - 1) >> shift, (Height + (1 << shift) - 1) >> shift);
        WaveletTransform.Restore(samples, width, height, stride, 4 - shift, cancellationToken);
        return new WaveletSamples(samples, width, height, stride);
    }

    private static short[] CreatePlaces()
    {
        short[] places = new short[Block * Block];
        for (int i = 0; i < places.Length; i++)
        {
            int row = 0,
                column = 0;
            for (int bit = 0; bit < 5; bit++)
            {
                column |= ((i >> (2 * bit)) & 1) << (4 - bit);
                row |= ((i >> ((2 * bit) + 1)) & 1) << (4 - bit);
            }

            places[i] = (short)((row << 5) | column);
        }

        return places;
    }

    // A band has nothing to tell before the first bit that can be there, and after the last one.
    private bool HasBits()
    {
        if (_band > 0)
            return _steps[_band] is > 0 and < 0x8000;
        bool hasBits = false;
        for (int i = 0; i < _coarseSteps.Length; i++)
        {
            bool isTold = _coarseSteps[i] is > 0 and < 0x8000;
            _flags[i] = isTold ? Unknown : Never;
            hasBits |= isTold;
        }

        return hasBits;
    }

    private void ReadBlock(ref ZpDecoder decoder, ref short[] block)
    {
        int first = Buckets[_band],
            count = Buckets[_band + 1] - first,
            flags = Flag(block, first, count);
        if (count < 16 || (flags & Active) != 0 || ((flags & Unknown) != 0 && decoder.Read(ref _blockState)))
            ReadNew(ref decoder, ref block, first, count, (flags & Active) != 0);
        if ((flags & Active) != 0)
            ReadMore(ref decoder, block.AsSpan(first * 16, count * 16));
    }

    private int Flag(short[] block, int first, int count)
    {
        Span<byte> flags = _flags.AsSpan(0, count * 16);
        if (_band > 0 && block.Length <= first * 16)
        {
            flags.Fill(Unknown);
            _bucketFlags.AsSpan(0, count).Fill(Unknown);
            return Unknown;
        }

        int all = 0;
        for (int bucket = 0; bucket < count; bucket++)
        {
            int one = 0;
            for (int i = bucket * 16; i < (bucket + 1) * 16; i++)
            {
                if (_band > 0 || flags[i] != Never)
                    flags[i] = (first * 16) + i < block.Length && block[(first * 16) + i] != 0 ? Active : Unknown;
                one |= flags[i];
            }

            _bucketFlags[bucket] = (byte)one;
            all |= one;
        }

        return all;
    }

    // The numbers that were nothing until now.
    private void ReadNew(ref ZpDecoder decoder, ref short[] block, int first, int count, bool isActive)
    {
        bool hasNew = false;
        for (int bucket = 0; bucket < count; bucket++)
        {
            if ((_bucketFlags[bucket] & Unknown) == 0)
                continue;
            // Four numbers of the coarser band lie where the bucket does.
            int near = 0;
            for (int i = (first + bucket) * 4; _band > 0 && i < ((first + bucket) * 4) + 4 && i < block.Length; i++)
                near += block[i] != 0 ? 1 : 0;
            near = Math.Min(near, 3) | (isActive ? 4 : 0);
            if (decoder.Read(ref _bucketStates[near + (_band * 8)]))
            {
                _bucketFlags[bucket] |= New;
                hasNew = true;
            }
        }

        if (!hasNew)
            return;
        int end = (first + count) * 16;
        if (block.Length < end)
            Array.Resize(ref block, end);
        for (int bucket = 0; bucket < count; bucket++)
        {
            if ((_bucketFlags[bucket] & New) == 0)
                continue;
            ReadOnlySpan<byte> flags = _flags.AsSpan(bucket * 16, 16);
            Span<short> values = block.AsSpan((first + bucket) * 16, 16);
            int shift = (_bucketFlags[bucket] & Active) != 0 ? 8 : 0,
                left = 0;
            foreach (byte flag in flags)
                left += (flag & Unknown) != 0 ? 1 : 0;
            for (int i = 0; i < 16; i++)
            {
                if ((flags[i] & Unknown) == 0)
                    continue;
                if (decoder.Read(ref _activeStates[shift + Math.Min(left, 7)]))
                {
                    int step = _band == 0 ? _coarseSteps[i] : _steps[_band],
                        value = step + (step >> 1) - (step >> 3);
                    values[i] = (short)(decoder.ReadEvenOfWavelets() ? -value : value);
                    left = 0;
                }

                left = Math.Max(left - 1, 0);
            }
        }
    }

    // A bit more of the numbers that were something already.
    private void ReadMore(ref ZpDecoder decoder, Span<short> values)
    {
        ReadOnlySpan<byte> flags = _flags.AsSpan(0, values.Length);
        int step = _steps[_band];
        for (int i = 0; i < values.Length; i++)
        {
            if ((flags[i] & Active) == 0)
                continue;
            if (_band == 0)
                step = _coarseSteps[i];
            int value = Math.Abs((int)values[i]);
            bool isMore;
            if (value <= 3 * step)
            {
                isMore = decoder.Read(ref _exactState);
                value += step >> 2;
            }
            else
            {
                isMore = decoder.ReadEvenOfWavelets();
            }

            value += isMore ? step >> 1 : (step >> 1) - step;
            values[i] = (short)(values[i] < 0 ? -value : value);
        }
    }
}

/// <summary>The samples of a plane, with six bits behind the point and the rows from the bottom.</summary>
internal readonly record struct WaveletSamples(short[] Values, int Width, int Height, int Stride)
{
    /// <summary>A sample as a number from -128 to 127.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Round(short value) => Math.Clamp((value + 32) >> 6, -128, 127);
}
