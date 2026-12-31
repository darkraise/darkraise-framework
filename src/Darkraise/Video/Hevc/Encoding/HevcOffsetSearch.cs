using Darkraise.Imaging.Codecs.Heic.Hevc;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Filters;
using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

namespace Darkraise.Video.Hevc.Encoding;

/// <summary>
/// Finds what is added to the samples of a picture behind the smoothing of its edges (sample adaptive offsets): for every 64 by 64 pixels
/// offsets by how a sample stands to two beside it, or by how large it is. An instance serves one thread.
/// </summary>
internal sealed class HevcOffsetSearch(Picture<ushort> source, HevcPictureMaps maps, byte[] contexts, double price, double weight)
{
    internal const byte Own = 0,
        AsLeft = 1,
        AsAbove = 2;

    private const int Kinds = HevcSaoSearchSimd.Categories,
        Bands = HevcSaoSearchSimd.Bands,
        Edges = 4;

    private readonly HevcPicture _picture = maps.Picture;
    private readonly int[][] _edgeSums = [new int[Edges * Kinds], new int[Edges * Kinds], new int[Edges * Kinds]];
    private readonly int[][] _edgeCounts = [new int[Edges * Kinds], new int[Edges * Kinds], new int[Edges * Kinds]];
    private readonly int[][] _bandSums = [new int[Bands], new int[Bands], new int[Bands]];
    private readonly int[][] _bandCounts = [new int[Bands], new int[Bands], new int[Bands]];

    // The squares of deeper samples are larger.
    private readonly double _scale = 1.0 / (1 << 2 * (maps.Sps.BitDepthLuma - 8));

    private int Most => (1 << Math.Min(maps.Sps.BitDepthLuma, 10) - 5) - 1;

    /// <summary>Finds those of 64 by 64 pixels, puts them into the maps, and tells whether they are those of a neighbour.</summary>
    internal byte Search(int row, int column)
    {
        for (int plane = 0; plane < 3; plane++)
            Measure(plane, row, column);
        int columns = maps.Sps.PicWidthInCtbs,
            at = 3 * (row * columns + column);
        Span<HevcSaoParameters> own = maps.Sao.AsSpan(at, 3);
        own.Clear();
        double cost = Choose(0, 1, own) + Choose(1, 2, own) + price * BitsOf(HevcContexts.SaoMergeFlag, 0);
        byte from = Own;
        if (column > 0)
            Try(maps.Sao.AsSpan(at - 3, 3), own, AsLeft, 0);
        if (row > 0)
            Try(maps.Sao.AsSpan(at - 3 * columns, 3), own, AsAbove, column > 0 ? 1 : 0);
        return from;

        void Try(ReadOnlySpan<HevcSaoParameters> other, Span<HevcSaoParameters> own, byte kind, int before)
        {
            double sum = price * (BitsOf(HevcContexts.SaoMergeFlag, 1) + before * BitsOf(HevcContexts.SaoMergeFlag, 0));
            for (int plane = 0; plane < 3; plane++)
                sum += ChangeOf(plane, other[plane]);
            if (sum >= cost)
                return;
            (cost, from) = (sum, kind);
            other.CopyTo(own);
        }
    }

    private double BitsOf(int context, int value) =>
        HevcEntropyBits.Table[contexts[context] ^ value] / (double)(1 << HevcBitCounter.FractionBits);

    private void Measure(int plane, int row, int column)
    {
        int shift = plane == 0 ? 0 : 1,
            size = 64 >> shift,
            stride = _picture.Width >> shift,
            x = column * size,
            y = row * size,
            width = Math.Min(size, stride - x),
            height = Math.Min(size, (_picture.Height >> shift) - y),
            at = y * stride + x;
        ReadOnlySpan<ushort> wanted = source.Planes[plane].AsSpan(at),
            made = _picture.Plane(plane).AsSpan(at);
        for (int edge = 0; edge < Edges; edge++)
        {
            int across = edge switch
            {
                0 => 1,
                1 => stride,
                2 => stride + 1,
                _ => stride - 1,
            };
            Range own = (edge * Kinds)..((edge + 1) * Kinds);
            HevcSaoSearchSimd.EdgeStatistics(
                wanted,
                made,
                stride,
                width,
                height,
                across,
                0xFFFF,
                _edgeSums[plane].AsSpan(own),
                _edgeCounts[plane].AsSpan(own)
            );
        }

        HevcSaoSearchSimd.BandStatistics(
            wanted,
            made,
            stride,
            width,
            height,
            maps.Sps.BitDepthLuma,
            _bandSums[plane],
            _bandCounts[plane]
        );
    }

    // Finds the offsets of a plane, or of both colours, which have the same kind of them.
    private double Choose(int first, int count, Span<HevcSaoParameters> chosen)
    {
        double least = price * BitsOf(HevcContexts.SaoTypeIdx, 0),
            isOn = price * (BitsOf(HevcContexts.SaoTypeIdx, 1) + 1);
        Span<HevcSaoParameters> tried = stackalloc HevcSaoParameters[2];
        Span<int> four = stackalloc int[4];
        for (int edge = 0; edge < Edges; edge++)
        {
            double cost = isOn + 2 * price;
            for (int i = 0; i < count; i++)
            {
                int plane = first + i;
                for (int kind = 0; kind < Kinds; kind++)
                {
                    int at = edge * Kinds + kind;
                    cost += Find(plane, _edgeSums[plane][at], _edgeCounts[plane][at], kind < 2 ? 1 : -1, out four[kind]);
                }

                tried[i] = Make(HevcSaoParameters.Edge, edge, 0, four);
            }

            if (cost < least)
            {
                least = cost;
                tried[..count].CopyTo(chosen[first..]);
            }
        }

        Span<int> offsets = stackalloc int[Bands];
        Span<double> costs = stackalloc double[Bands];
        double sum = isOn;
        for (int i = 0; i < count; i++)
        {
            int plane = first + i,
                best = 0;
            for (int band = 0; band < Bands; band++)
                costs[band] = Find(plane, _bandSums[plane][band], _bandCounts[plane][band], 0, out offsets[band]);
            double ofBest = double.MaxValue;
            for (int band = 0; band <= Bands - 4; band++)
            {
                double own = costs[band] + costs[band + 1] + costs[band + 2] + costs[band + 3];
                if (own < ofBest)
                    (ofBest, best) = (own, band);
            }

            sum += ofBest + 5 * price;
            tried[i] = Make(HevcSaoParameters.Band, 0, best, offsets.Slice(best, 4));
        }

        if (sum < least)
        {
            least = sum;
            tried[..count].CopyTo(chosen[first..]);
        }

        return least;
    }

    // Finds the offset of some samples, and what it costs, less the error that it takes away.
    private double Find(int plane, int sum, int count, int sign, out int best)
    {
        best = 0;
        double least = price;
        if (count == 0)
            return least;
        int mean = (int)Math.Round(sum / (double)count),
            way = Math.Sign(mean);
        if (sign != 0 && way != sign)
            return least;
        for (int size = Math.Min(Math.Abs(mean), Most); size > 0; size--)
        {
            int bits = size + (size < Most ? 1 : 0) + (sign == 0 ? 1 : 0);
            double cost = price * bits + ChangeOf(plane, sum, count, way * size);
            if (cost < least)
                (least, best) = (cost, way * size);
        }

        return least;
    }

    private double ChangeOf(int plane, long sum, long count, int offset) =>
        (plane == 0 ? 1 : weight) * _scale * (count * offset * offset - 2 * offset * sum);

    private double ChangeOf(int plane, in HevcSaoParameters own)
    {
        if (own.Type == HevcSaoParameters.Off)
            return 0;
        bool isBand = own.Type == HevcSaoParameters.Band;
        int at = isBand ? own.BandPosition : own.EdgeClass * Kinds;
        int[] sums = isBand ? _bandSums[plane] : _edgeSums[plane],
            counts = isBand ? _bandCounts[plane] : _edgeCounts[plane];
        return ChangeOf(plane, sums[at], counts[at], own.Offset0)
            + ChangeOf(plane, sums[at + 1], counts[at + 1], own.Offset1)
            + ChangeOf(plane, sums[at + 2], counts[at + 2], own.Offset2)
            + ChangeOf(plane, sums[at + 3], counts[at + 3], own.Offset3);
    }

    private static HevcSaoParameters Make(int type, int edge, int band, ReadOnlySpan<int> four) =>
        new()
        {
            Type = type,
            EdgeClass = edge,
            BandPosition = band,
            Offset0 = four[0],
            Offset1 = four[1],
            Offset2 = four[2],
            Offset3 = four[3],
        };
}
