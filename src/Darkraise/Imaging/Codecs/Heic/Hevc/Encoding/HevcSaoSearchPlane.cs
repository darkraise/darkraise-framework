// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/sao.c, src/strategies/generic/sao_shared_generics.h
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// One plane as the SAO search sees it: its samples, its block of the CTU at hand, cut to the picture, and what each edge
// class and band of that block is off by. All positions are in the plane's own samples.
internal sealed class HevcSaoSearchPlane
{
    internal const int EdgeClasses = 4;

    private const int Categories = HevcSaoSearchSimd.Categories;
    private const int Bands = HevcSaoSearchSimd.Bands;
    private const int AllBits = 0xffff;

    private readonly ushort[] _source;
    private readonly int _bitDepth;
    private readonly int _pictureHeight;

    // By category within the edge class, and by band: the number of samples and the sum of source - deblocked. A change of
    // the count samples by offset changes their squared error by count * offset^2 - 2 * offset * sum.
    private readonly int[] _edgeSums = new int[EdgeClasses * Categories];
    private readonly int[] _edgeCounts = new int[EdgeClasses * Categories];
    private readonly int[] _bandSums = new int[Bands];
    private readonly int[] _bandCounts = new int[Bands];

    internal HevcSaoSearchPlane(HevcEncoderPicture picture, int component)
    {
        _source = picture.Source[component];
        Unfiltered = picture.Unfiltered[component];
        Deblocked = picture.Deblocked[component];
        Shift = component == 0 ? 0 : 1;
        Stride = picture.Width >> Shift;
        _pictureHeight = picture.Height >> Shift;
        _bitDepth = picture.Settings.BitDepth;
    }

    internal ushort[] Unfiltered { get; }

    internal ushort[] Deblocked { get; }

    // The plane's width too.
    internal int Stride { get; }

    // 1 where the plane has half the luma's width and height.
    internal int Shift { get; }

    internal int X { get; private set; }

    internal int Y { get; private set; }

    internal int Width { get; private set; }

    internal int Height { get; private set; }

    // The index of the block's first sample.
    internal int Start => (Y * Stride) + X;

    internal static int LargestOffset(int bitDepth) => (1 << (Math.Min(bitDepth, 10) - 5)) - 1;

    // The block of the CTU at the luma sample (x, y).
    internal void MoveTo(int x, int y)
    {
        int size = HevcCtu.Size >> Shift;
        X = x >> Shift;
        Y = y >> Shift;
        Width = Math.Min(size, Stride - X);
        Height = Math.Min(size, _pictureHeight - Y);
    }

    internal void Measure()
    {
        for (int edgeClass = 0; edgeClass < EdgeClasses; edgeClass++)
        {
            Range categories = CategoriesOf(edgeClass);
            MeasureEdge(edgeClass, AllBits, _edgeSums.AsSpan(categories), _edgeCounts.AsSpan(categories));
        }

        HevcSaoSearchSimd.BandStatistics(
            _source.AsSpan(Start),
            Deblocked.AsSpan(Start),
            Stride,
            Width,
            Height,
            _bitDepth,
            _bandSums,
            _bandCounts
        );
    }

    // The offsets that lower the squared error most, without those that would sharpen an edge, which have no syntax.
    internal HevcSaoParameters BestEdge(int edgeClass)
    {
        ReadOnlySpan<int> sums = _edgeSums.AsSpan(CategoriesOf(edgeClass));
        ReadOnlySpan<int> counts = _edgeCounts.AsSpan(CategoriesOf(edgeClass));
        return new HevcSaoParameters
        {
            Type = HevcSaoParameters.Edge,
            EdgeClass = edgeClass,
            Offset0 = Math.Max(MeanError(sums[0], counts[0]), 0),
            Offset1 = Math.Max(MeanError(sums[1], counts[1]), 0),
            Offset2 = Math.Min(MeanError(sums[2], counts[2]), 0),
            Offset3 = Math.Min(MeanError(sums[3], counts[3]), 0),
        };
    }

    // The four bands in a row whose offsets lower the squared error most. Kvazaar tries the offsets of a band from the mean
    // error towards 0 and, since it never notes the best one's error, keeps the last: none is larger than 1. It does not
    // try the last four bands either.
    internal HevcSaoParameters BestBand()
    {
        Span<int> offsets = stackalloc int[Bands];
        Span<int> changes = stackalloc int[Bands];
        for (int band = 0; band < Bands; band++)
        {
            offsets[band] = Math.Sign(MeanError(_bandSums[band], _bandCounts[band]));
            changes[band] = Change(_bandSums[band], _bandCounts[band], offsets[band]);
        }

        int least = int.MaxValue;
        int first = 0;
        for (int band = 0; band < Bands - 4; band++)
        {
            int change = changes[band] + changes[band + 1] + changes[band + 2] + changes[band + 3];
            if (change < least)
            {
                least = change;
                first = band;
            }
        }

        return new HevcSaoParameters
        {
            Type = HevcSaoParameters.Band,
            BandPosition = first,
            Offset0 = offsets[first],
            Offset1 = offsets[first + 1],
            Offset2 = offsets[first + 2],
            Offset3 = offsets[first + 3],
        };
    }

    // By how much the parameters change the block's squared error.
    internal int Distortion(HevcSaoParameters p)
    {
        if (p.Type == HevcSaoParameters.Band)
            return Change(_bandSums.AsSpan(p.BandPosition), _bandCounts.AsSpan(p.BandPosition), p);
        if (p.Type != HevcSaoParameters.Edge)
            return 0;
        if (_bitDepth == 8)
            return EdgeEstimate(p);

        // Kvazaar's kernel reads its samples into bytes, so it sorts deeper ones by their low eight bits alone.
        Span<int> sums = stackalloc int[Categories];
        Span<int> counts = stackalloc int[Categories];
        MeasureEdge(p.EdgeClass, 0xff, sums, counts);
        return Change(sums, counts, p);
    }

    // The change the edge offsets are chosen by, which counts all the samples' bits.
    internal int EdgeEstimate(HevcSaoParameters p)
    {
        Range categories = CategoriesOf(p.EdgeClass);
        return Change(_edgeSums.AsSpan(categories), _edgeCounts.AsSpan(categories), p);
    }

    private static Range CategoriesOf(int edgeClass) => (edgeClass * Categories)..((edgeClass + 1) * Categories);

    // The step to the second neighbour: right, below, below right or below left. The first is as far the other way.
    private void MeasureEdge(int edgeClass, int mask, Span<int> sums, Span<int> counts)
    {
        int across = edgeClass switch
        {
            0 => 1,
            1 => Stride,
            2 => Stride + 1,
            _ => Stride - 1,
        };
        HevcSaoSearchSimd.EdgeStatistics(
            _source.AsSpan(Start),
            Deblocked.AsSpan(Start),
            Stride,
            Width,
            Height,
            across,
            mask,
            sums,
            counts
        );
    }

    private int MeanError(int sum, int count)
    {
        if (count == 0)
            return 0;
        int largest = LargestOffset(_bitDepth);
        return Math.Clamp((sum + (count >> 1)) / count, -largest, largest);
    }

    private static int Change(ReadOnlySpan<int> sums, ReadOnlySpan<int> counts, HevcSaoParameters p) =>
        Change(sums[0], counts[0], p.Offset0)
        + Change(sums[1], counts[1], p.Offset1)
        + Change(sums[2], counts[2], p.Offset2)
        + Change(sums[3], counts[3], p.Offset3);

    private static int Change(int sum, int count, int offset) => (count * offset * offset) - (2 * offset * sum);
}
