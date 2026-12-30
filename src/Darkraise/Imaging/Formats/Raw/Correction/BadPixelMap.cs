using System.Buffers.Binary;
using System.Numerics;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>
/// One bit for each sample of a one-channel picture, set where the sample is bad. Several threads may use different rows at
/// once.
/// </summary>
internal sealed class BadPixelMap : IDisposable
{
    /// <summary>How far <see cref="GoodAround"/> sees to both sides.</summary>
    public const int Reach = 8;

    // A row has a byte before its first and two after its last, so that a window of four bytes never leaves it.
    private const int Before = 1;
    private const int After = 2;

    private readonly byte[] _bits;
    private readonly int _stride;

    public BadPixelMap(int width, int height)
    {
        (Width, Height) = (width, height);
        _stride = Before + RowBytes(width) + After;
        int size = (int)Bytes(width, height);
        _bits = CodecBuffers.Rent(size);
        _bits.AsSpan(0, size).Clear();
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>The bytes a map of this size holds.</summary>
    public static long Bytes(int width, int height) => (long)(Before + RowBytes(width) + After) * height;

    public void Mark(int x, int y) => _bits[y * _stride + Before + (x >> 3)] |= (byte)(1 << (x & 7));

    /// <summary>Marks the columns from <paramref name="left"/> up to, not including, <paramref name="right"/>.</summary>
    public void Mark(int left, int right, int y)
    {
        for (; left < right && (left & 7) != 0; left++)
            Mark(left, y);
        for (; left < right && (right & 7) != 0; right--)
            Mark(right - 1, y);
        if (left < right)
            _bits.AsSpan(y * _stride + Before + (left >> 3), (right - left) >> 3).Fill(byte.MaxValue);
    }

    /// <summary>
    /// The good samples of a row from <see cref="Reach"/> columns before the column <paramref name="x"/> of the picture to as
    /// many after it, the first in the lowest bit. What is outside the picture is not good.
    /// </summary>
    public uint GoodAround(int x, int y)
    {
        if ((uint)y >= (uint)Height)
            return 0;

        uint good = ~BinaryPrimitives.ReadUInt32LittleEndian(_bits.AsSpan(y * _stride + (x >> 3), sizeof(uint))) >> (x & 7);
        int first = Math.Max(0, Reach - x);
        int end = Math.Min(2 * Reach + 1, Width - x + Reach);
        return good & (uint.MaxValue << first) & ((1u << end) - 1);
    }

    /// <summary>The first bad sample of a row at or after <paramref name="x"/>, or -1.</summary>
    public int NextBad(int x, int y)
    {
        if (x >= Width)
            return -1;

        ReadOnlySpan<byte> row = _bits.AsSpan(y * _stride + Before, RowBytes(Width));
        int at = x >> 3;
        int bits = row[at] >> (x & 7);
        if (bits != 0)
            return x + BitOperations.TrailingZeroCount(bits);

        int skipped = row[(at + 1)..].IndexOfAnyExcept((byte)0);
        return skipped < 0 ? -1 : (at + 1 + skipped) * 8 + BitOperations.TrailingZeroCount(row[at + 1 + skipped]);
    }

    public void Dispose() => CodecBuffers.Return(_bits);

    private static int RowBytes(int width) => (width + 7) >> 3;
}
