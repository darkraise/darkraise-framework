using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>
/// What of a template is compared at a position: its opaque pixels (level 0), or the averages of its wholly opaque
/// <see cref="PixelBlocks"/> from one offset on.
/// </summary>
/// <remarks>
/// Averages prove how much the pixels differ at least. Take one channel of a block of p pixels: what its pixels differ
/// by adds up to no less than the difference of the two sums, and p times the difference of the two averages, each
/// rounded to nearest, is at most p - 1 more than that. So where n blocks differ by D in all three channels, their
/// pixels differ by at least p * D - 3 * n * (p - 1).
/// </remarks>
internal sealed class TemplateLayer
{
    const int VectorPixels = 4;
    const uint Alpha = 0xFF000000;

    readonly int _areaShift;
    readonly long _rounding;
    readonly int _width;
    readonly bool _vectors;

    // Every pixel counts.
    readonly bool _solid;

    // Rows of whole vectors. A pixel that counts has alpha 255 and any other is 0, so the alpha is also the mask.
    readonly uint[] _pixels;
    readonly int _rowLength;

    // The rows with a pixel that counts.
    readonly int[] _rows;

    /// <summary>
    /// The layer of a template whose <paramref name="sums"/> hold, for each pixel, those of the block of
    /// <paramref name="level"/> that starts there. Without <paramref name="vectors"/> it compares pixel by pixel, as it
    /// does on a machine that has no SSE2.
    /// </summary>
    internal TemplateLayer(ulong[] sums, int templateWidth, int level, int offsetX, int offsetY, bool vectors)
    {
        _areaShift = 2 * level;
        _width = (templateWidth - offsetX) >> level;
        _rowLength = (_width + VectorPixels - 1) / VectorPixels * VectorPixels;
        // Three pixels or fewer fill no vector, and at level 0 the haystack can end with them.
        _vectors = vectors && Sse2.IsSupported && (level > 0 || _width >= VectorPixels);
        var height = (sums.Length / templateWidth - offsetY) >> level;
        _pixels = new uint[_rowLength * height];
        var rows = new List<int>();
        for (var y = 0; y < height; y++)
        {
            var before = Count;
            for (var x = 0; x < _width; x++)
            {
                var sum = sums[((y << level) + offsetY) * templateWidth + (x << level) + offsetX];
                if (sum == PixelBlocks.Transparent)
                    continue;
                _pixels[y * _rowLength + Slot(x)] = Alpha | PixelBlocks.Average(sum, level);
                Count++;
            }
            if (Count > before)
                rows.Add(y);
        }
        _rows = [.. rows];
        _solid = Count == _width * height;
        _rounding = 3L * Count * ((1 << _areaShift) - 1);
    }

    /// <summary>The number of pixels, or of blocks, that are compared.</summary>
    internal int Count { get; }

    /// <summary>The largest <see cref="Difference"/> with which the template's pixels can still differ by <paramref name="error"/>.</summary>
    internal long Allowance(long error) => (error + _rounding) >> _areaShift;

    /// <summary>What the template's pixels differ by at least where this layer differs by <paramref name="difference"/>.</summary>
    internal long Bound(long difference) => Math.Max(0, (difference << _areaShift) - _rounding);

    /// <summary>
    /// The summed difference of red, green and blue from the pixels of the haystack, or from its averages of the same
    /// level, or -1 once a row ends above <paramref name="limit"/>. The first pixel compared is
    /// <paramref name="haystack"/>[<paramref name="at"/>] and the next row is <paramref name="stride"/> on;
    /// <paramref name="rows"/> counts the rows compared.
    /// </summary>
    internal long Difference(uint[] haystack, int at, int stride, long limit, out int rows)
    {
        Debug.Assert(
            _rows.Length == 0 || at + _rows[^1] * stride + (_vectors ? Math.Max(_width, VectorPixels) : _width) <= haystack.Length
        );
        ref var haystackStart = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(haystack), at);
        ref var templateStart = ref MemoryMarshal.GetArrayDataReference(_pixels);
        long difference = 0;
        rows = 0;
        foreach (var row in _rows)
        {
            ref var haystackRow = ref Unsafe.Add(ref haystackStart, row * stride);
            ref var templateRow = ref Unsafe.Add(ref templateStart, row * _rowLength);
            difference += _vectors ? VectorRow(ref haystackRow, ref templateRow) : ScalarRow(ref haystackRow, ref templateRow);
            rows++;
            if (difference > limit)
                return -1;
        }
        return difference;
    }

    /// <summary>The summed difference of the red, green and blue of two pixels.</summary>
    internal static int PixelDifference(uint a, uint b) =>
        Math.Abs((int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF))
        + Math.Abs((int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF))
        + Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF));

    // Where a column lies in its row of vectors: the last vector ends with the last column, so that it reads no pixel
    // right of the template, and the columns it shares with the vector before it count there only.
    int Slot(int x) => x < _rowLength - VectorPixels ? x : x + _rowLength - Math.Max(_width, VectorPixels);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    long VectorRow(ref uint haystack, ref uint template)
    {
        var last = (nuint)(_rowLength - VectorPixels);
        var sum = Vector128<ulong>.Zero;
        nuint i = 0;
        if (_solid)
        {
            // Without a mask and with two sums, which need not wait for each other, a row takes about a fifth less time.
            var alpha = Vector128.Create(Alpha);
            var other = Vector128<ulong>.Zero;
            for (; i + VectorPixels < last; i += 2 * VectorPixels)
            {
                var next = i + VectorPixels;
                sum += VectorDifference(Vector128.LoadUnsafe(ref haystack, i) | alpha, Vector128.LoadUnsafe(ref template, i));
                other += VectorDifference(
                    Vector128.LoadUnsafe(ref haystack, next) | alpha,
                    Vector128.LoadUnsafe(ref template, next)
                );
            }
            sum += other;
        }
        for (; i < last; i += VectorPixels)
            sum += MaskedDifference(Vector128.LoadUnsafe(ref haystack, i), Vector128.LoadUnsafe(ref template, i));
        var lastColumn = (nuint)Math.Max(0, _width - VectorPixels);
        sum += MaskedDifference(Vector128.LoadUnsafe(ref haystack, lastColumn), Vector128.LoadUnsafe(ref template, last));
        return (long)Vector128.Sum(sum);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<ulong> MaskedDifference(Vector128<uint> haystack, Vector128<uint> template)
    {
        var counts = Vector128.ShiftRightArithmetic(template.AsInt32(), 31).AsUInt32();
        var pixels = (haystack | Vector128.Create(Alpha)) & counts;
        return VectorDifference(pixels, template);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<ulong> VectorDifference(Vector128<uint> pixels, Vector128<uint> template) =>
        Sse2.SumAbsoluteDifferences(pixels.AsByte(), template.AsByte()).AsUInt64();

    long ScalarRow(ref uint haystack, ref uint template)
    {
        long difference = 0;
        for (var x = 0; x < _width; x++)
        {
            var pixel = Unsafe.Add(ref template, Slot(x));
            if (pixel != 0)
                difference += PixelDifference(Unsafe.Add(ref haystack, x), pixel);
        }
        return difference;
    }
}
