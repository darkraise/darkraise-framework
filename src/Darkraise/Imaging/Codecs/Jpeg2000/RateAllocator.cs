// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/tcd.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// Shares a tile's coding passes out to its layers: a layer takes from every block the passes whose error reduction a
// byte is over a threshold, which a bisection looks for. Double arithmetic in OpenJPEG's order, so that the same passes
// are taken.
internal sealed class RateAllocator(CodedTile tile, PacketWriter packets, CancellationToken cancellationToken)
{
    private const int MaxTrials = 128;

    // DBL_EPSILON of C, which is not double.Epsilon.
    private const double ComparisonMargin = 2.2204460492503131e-16;

    private int _trials;

    // The error the passes of the layer last made take away (distolayer).
    private double _layerDistortion;

    // limits: for each layer the bytes the tile's packets may take up to and with it, or 0 for every pass that is left.
    internal void AllocateByRate(ReadOnlySpan<long> limits)
    {
        var (least, most) = GetSlopes();
        for (int layer = 0; layer < limits.Length; layer++)
            MakeLayer(layer, limits[layer] > 0 ? FindThreshold(layer, limits[layer], least, most) : -1);
    }

    // decibels: for each layer the peak signal-to-noise ratio to reach, or 0 for every pass that is left. squaredPeak: the
    // largest squared error the tile can have, all samples summed (maxSE).
    internal void AllocateByQuality(IReadOnlyList<float> decibels, double squaredPeak)
    {
        var (least, most) = GetSlopes();
        double reached = 0;
        for (int layer = 0; layer < decibels.Count; layer++)
        {
            double threshold = -1;
            if (decibels[layer] > 0)
            {
                double target = tile.Distortion - squaredPeak / Math.Pow(10, decibels[layer] / 10);
                threshold = FindThreshold(layer, target, reached, least, most);
            }
            MakeLayer(layer, threshold);
            reached += _layerDistortion;
        }
    }

    private (double Least, double Most) GetSlopes()
    {
        double least = double.MaxValue;
        double most = 0;
        foreach (CodedBlock block in tile.Blocks)
            for (int pass = 0; pass < block.Passes.Length; pass++)
            {
                int bytes = block.BytesOf(pass + 1) - block.BytesOf(pass);
                if (bytes == 0)
                    continue;
                double slope = (block.DistortionOf(pass + 1) - block.DistortionOf(pass)) / bytes;
                if (slope < least)
                    least = slope;
                if (slope > most)
                    most = slope;
            }
        return (least, most);
    }

    // The threshold whose layer is the largest that keeps to limit.
    private double FindThreshold(int layer, long limit, double low, double high)
    {
        double threshold = 0;
        double stable = 0;
        bool fits = false;
        for (int i = 0; i < MaxTrials && TryHalve(low, high, ref threshold); i++)
        {
            bool isSame = MakeLayer(layer, threshold) && i != 0;
            if (!isSame)
                fits = packets.Fits(layer, limit, cancellationToken);
            if (fits)
                high = stable = threshold;
            else
                low = threshold;
        }
        return stable == 0 ? threshold : stable;
    }

    // The threshold whose layer is the largest that stays under target, with what the layers before it reached.
    private double FindThreshold(int layer, double target, double reached, double low, double high)
    {
        double threshold = 0;
        double stable = 0;
        for (int i = 0; i < MaxTrials && TryHalve(low, high, ref threshold); i++)
        {
            MakeLayer(layer, threshold);
            if (reached + _layerDistortion < target)
                high = stable = threshold;
            else
                low = threshold;
        }
        return stable == 0 ? threshold : stable;
    }

    // False when the threshold no longer moves.
    private bool TryHalve(double low, double high, ref double threshold)
    {
        double next = (low + high) / 2;
        if (Math.Abs(next - threshold) <= 0.5 * 1e-5 * threshold)
            return false;
        threshold = next;
        Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.RateTrial, _trials++, cancellationToken);
        return true;
    }

    // Gives the layer the passes over the threshold, all that are left when it is negative. Returns whether they are the
    // passes it had.
    private bool MakeLayer(int layer, double threshold)
    {
        bool isSame = true;
        _layerDistortion = 0;
        Span<byte> ends = tile.PassesThrough(layer);
        for (int i = 0; i < ends.Length; i++)
        {
            CodedBlock block = tile.Blocks[i];
            int start = tile.PassesBefore(layer, i);
            int end = threshold < 0 ? block.Passes.Length : FindEnd(block, start, threshold);
            isSame &= ends[i] == end;
            ends[i] = (byte)end;
            if (end > start)
                _layerDistortion += block.DistortionOf(end) - block.DistortionOf(start);
        }
        return isSame;
    }

    private static int FindEnd(in CodedBlock block, int start, double threshold)
    {
        int end = start;
        for (int pass = start; pass < block.Passes.Length; pass++)
        {
            int bytes = block.BytesOf(pass + 1) - block.BytesOf(end);
            double distortion = block.DistortionOf(pass + 1) - block.DistortionOf(end);
            if (bytes == 0 ? distortion != 0 : threshold - distortion / bytes < ComparisonMargin)
                end = pass + 1;
        }
        return end;
    }
}
