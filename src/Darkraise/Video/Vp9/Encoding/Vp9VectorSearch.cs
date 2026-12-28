using Darkraise.Video.Encoders;

namespace Darkraise.Video.Vp9.Encoding;

/// <summary>Finds vectors as VP9 writes them.</summary>
internal sealed class Vp9VectorSearch(Vp9Costs costs) : KernelVectorSearch
{
    protected override int CostOf(int down, int across, bool isFine) => costs.OfVector(down, across, isFine);

    protected override ReadOnlySpan<short> KernelsOf(int filter, int side) => Vp9Tables.Kernels.Slice(filter * 16 * 8, 16 * 8);
}
