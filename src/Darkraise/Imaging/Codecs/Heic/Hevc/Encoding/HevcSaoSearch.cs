// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/sao.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Filters;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// The deblocking the SAO decision looks at, and that decision. An instance serves one picture on one thread.
internal sealed partial class HevcSaoSearch
{
    private const int OneBit = 1 << HevcBitCounter.FractionBits;

    private readonly HevcEncoderPicture _picture;
    private readonly HevcSaoSearchPlane[] _planes;
    private readonly double _lambda;
    private readonly int _largestOffset;
    private readonly int _beta;
    private readonly int _tcLuma;
    private readonly int _tcChroma;

    internal HevcSaoSearch(HevcEncoderPicture picture)
    {
        ArgumentNullException.ThrowIfNull(picture);
        _picture = picture;
        (int bitDepth, int qp, _) = picture.Settings;
        _planes = new HevcSaoSearchPlane[picture.Deblocked.Length];
        for (int c = 0; c < _planes.Length; c++)
            _planes[c] = new HevcSaoSearchPlane(picture, c);
        _lambda = HevcLambda.For(qp);
        _largestOffset = HevcSaoSearchPlane.LargestOffset(bitDepth);
        _beta = HevcDeblocking.Beta(qp, 0, bitDepth);
        _tcLuma = HevcDeblocking.Tc(qp, IntraBs, 0, bitDepth);
        _tcChroma = HevcDeblocking.Tc(HevcDeblocking.ChromaQp(qp), IntraBs, 0, bitDepth);
    }

    // After the CTU search of the same CTU: deblocks it into the picture's Deblocked samples in Kvazaar's order, which
    // leaves the samples near its right and bottom edges to the CTUs that follow, then chooses its SAO parameters from
    // those samples and the merge candidates. contexts are the committed states and are only read.
    internal void Search(HevcCtu ctu, ReadOnlySpan<byte> contexts)
    {
        foreach (HevcSaoSearchPlane plane in _planes)
        {
            plane.MoveTo(ctu.X, ctu.Y);
            Deblock(plane);
            plane.Measure();
        }

        ReadOnlySpan<int> table = HevcEntropyBits.Table;
        int mergeState = contexts[HevcContexts.SaoMergeFlag];
        int typeState = contexts[HevcContexts.SaoTypeIdx];
        bool hasLeft = ctu.X > 0;
        bool hasUp = ctu.Y > 0;
        int notMergedBits = ((hasLeft ? 1 : 0) + (hasUp ? 1 : 0)) * table[mergeState];
        int offBits = notMergedBits + table[typeState];
        int onBits = notMergedBits + table[typeState ^ 1] + OneBit;

        ctu.Sao.AsSpan().Clear();
        Span<HevcSaoParameters> chosen = ctu.Sao.AsSpan(0, _planes.Length);
        int own = Choose(_planes.AsSpan(0, 1), chosen[..1], offBits, onBits);
        if (_picture.HasChroma)
            own += Choose(_planes.AsSpan(1), chosen[1..], offBits, onBits);

        int at = 3 * ((ctu.Y / HevcCtu.Size * _picture.WidthInCtus) + (ctu.X / HevcCtu.Size));
        ReadOnlySpan<HevcSaoParameters> left = hasLeft ? _picture.Sao.AsSpan(at - 3, _planes.Length) : default;
        ReadOnlySpan<HevcSaoParameters> up = hasUp
            ? _picture.Sao.AsSpan(at - (3 * _picture.WidthInCtus), _planes.Length)
            : default;
        int upCost = hasUp ? MergeCost(up, table[mergeState] + table[mergeState ^ 1]) : 0;
        int leftCost = hasLeft ? MergeCost(left, table[mergeState ^ 1]) : 0;
        ctu.MergeUp = hasUp && upCost <= own;
        ctu.MergeLeft = hasLeft && leftCost <= own && (!ctu.MergeUp || leftCost < upCost);
        if (ctu.MergeLeft)
        {
            ctu.MergeUp = false;
            left.CopyTo(chosen);
        }
        else if (ctu.MergeUp)
        {
            up.CopyTo(chosen);
        }

        ctu.Sao.CopyTo(_picture.Sao, at);
    }

    // The cheapest of edge offsets, band offsets and none for luma, or for Cb and Cr, which share the type and the edge
    // class. Returns its cost.
    private int Choose(ReadOnlySpan<HevcSaoSearchPlane> planes, Span<HevcSaoParameters> chosen, int offBits, int onBits)
    {
        int edgeCost = ChooseEdge(planes, chosen, onBits);

        Span<HevcSaoParameters> band = stackalloc HevcSaoParameters[planes.Length];
        int bandBits = onBits;
        int bandCost = 0;
        for (int i = 0; i < planes.Length; i++)
        {
            band[i] = planes[i].BestBand();
            bandCost += planes[i].Distortion(band[i]);
            bandBits += (5 + OffsetBits(band[i], isSigned: true)) * OneBit;
        }

        bandCost += Cost(bandBits);
        int cost = Math.Min(edgeCost, bandCost);
        if (bandCost < edgeCost)
            band.CopyTo(chosen);

        int offCost = Cost(offBits);
        if (cost < offCost)
            return cost;
        chosen.Clear();
        return offCost;
    }

    private int ChooseEdge(ReadOnlySpan<HevcSaoSearchPlane> planes, Span<HevcSaoParameters> chosen, int onBits)
    {
        Span<HevcSaoParameters> candidate = stackalloc HevcSaoParameters[planes.Length];
        int least = int.MaxValue;
        int cost = 0;
        for (int edgeClass = 0; edgeClass < HevcSaoSearchPlane.EdgeClasses; edgeClass++)
        {
            int bits = onBits + (2 * OneBit);
            int estimate = 0;
            for (int i = 0; i < planes.Length; i++)
            {
                candidate[i] = planes[i].BestEdge(edgeClass);
                estimate += planes[i].EdgeEstimate(candidate[i]);
                bits += OffsetBits(candidate[i], isSigned: false) * OneBit;
            }

            int rate = Cost(bits);
            if (estimate + rate >= least)
                continue;
            least = estimate + rate;
            cost = rate;
            candidate.CopyTo(chosen);
        }

        for (int i = 0; i < planes.Length; i++)
            cost += planes[i].Distortion(chosen[i]);
        return cost;
    }

    // Kvazaar charges luma and chroma the merge flags each.
    private int MergeCost(ReadOnlySpan<HevcSaoParameters> candidate, int bits)
    {
        int cost = Cost(bits) * (_picture.HasChroma ? 2 : 1);
        for (int c = 0; c < candidate.Length; c++)
            cost += _planes[c].Distortion(candidate[c]);
        return cost;
    }

    private int Cost(int bits) => (int)((bits / (double)OneBit * _lambda) + 0.5);

    private int OffsetBits(HevcSaoParameters p, bool isSigned) =>
        OffsetBits(p.Offset0, isSigned)
        + OffsetBits(p.Offset1, isSigned)
        + OffsetBits(p.Offset2, isSigned)
        + OffsetBits(p.Offset3, isSigned);

    // One more than the syntax spends on an offset that is not 0, as Kvazaar estimates it.
    private int OffsetBits(int offset, bool isSigned)
    {
        int magnitude = Math.Abs(offset);
        if (magnitude == 0)
            return 1;
        return magnitude + (magnitude == _largestOffset ? 1 : 2) + (isSigned ? 1 : 0);
    }
}
