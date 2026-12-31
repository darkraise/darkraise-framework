using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Av1.Encoding;

/// <summary>What the vectors of a picture cost.</summary>
internal sealed class Av1VectorCosts
{
    /// <summary>The largest difference of two vectors that has a name.</summary>
    internal const int Most = (1 << 14) - 1;

    private const int Never = 1 << 24;

    private readonly ushort[] _down = new ushort[2 * Most + 1];
    private readonly ushort[] _across = new ushort[2 * Most + 1];
    private readonly int[] _directions = new int[4];

    internal Av1VectorCosts(Av1ModeCoder coder)
    {
        for (int i = 0; i < 4; i++)
            _directions[i] = SymbolCosts.CostOf(i, coder.Odds.NmvcJointsCdf());
        for (int length = 1; length <= Most; length++)
        {
            (_down[Most + length], _down[Most - length]) = (CostOf(length, true), CostOf(-length, true));
            (_across[Most + length], _across[Most - length]) = (CostOf(length, false), CostOf(-length, false));
        }

        ushort CostOf(int value, bool isDown)
        {
            var costs = new SymbolCosts();
            coder.CodeComponent(ref costs, value, isDown);
            return (ushort)costs.Sum;
        }
    }

    /// <summary>Tells what a vector costs, by how far it is from where it is expected.</summary>
    internal int Of(int down, int across) =>
        CanSay(down, across)
            ? _directions[(down != 0 ? 2 : 0) | (across != 0 ? 1 : 0)] + _down[Most + down] + _across[Most + across]
            : Never;

    /// <summary>Whether a difference has a name: where a vector is expected can be far from all that is searched.</summary>
    internal static bool CanSay(int down, int across) => Math.Abs(down) <= Most && Math.Abs(across) <= Most;
}

/// <summary>Finds vectors as AV1 writes them.</summary>
internal sealed class Av1VectorSearch(Av1VectorCosts costs) : KernelVectorSearch
{
    // The three ways to mix samples, each for long and for short sides; their weights add up to 128, and AV1's to 64.
    private static readonly short[] Kernels = MakeKernels();

    protected override int CostOf(int down, int across, bool isFine) => costs.Of(down, across);

    protected override ReadOnlySpan<short> KernelsOf(int filter, int side) =>
        Kernels.AsSpan((side > 4 ? 2 * filter : 2 * filter + 1) * 16 * InterFilters.Taps, 16 * InterFilters.Taps);

    private static short[] MakeKernels()
    {
        var kernels = new List<short>();
        for (int filter = 0; filter < ModeInfoReader.SwitchableFilters; filter++)
        {
            foreach (short tap in InterFilters.Kind(filter, 8))
                kernels.Add((short)(2 * tap));
            foreach (short tap in InterFilters.Kind(filter, 4))
                kernels.Add((short)(2 * tap));
        }

        return [.. kernels];
    }
}
