using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Inter;

// pred_weight_table() of 7.3.6.3 with the derivations of 7.4.7.3: a weight and an offset, the latter at 8 bits, for each
// list, reference index and component.
internal sealed class HevcWeights
{
    private const int MostIndexes = 16;
    private const int Components = 3;
    private const int HalfRange = 128;

    private readonly (int Weight, int Offset)[] _factors = new (int, int)[2 * MostIndexes * Components];

    private HevcWeights(int lumaDenominator, int chromaDenominator)
    {
        LumaDenominator = lumaDenominator;
        ChromaDenominator = chromaDenominator;
    }

    // luma_log2_weight_denom and ChromaLog2WeightDenom.
    internal int LumaDenominator { get; }

    internal int ChromaDenominator { get; }

    internal (int Weight, int Offset) Factor(int list, int index, int component) =>
        _factors[(((list * MostIndexes) + index) * Components) + component];

    // active: the number of active indexes of each list, 0 for list 1 of a P slice.
    internal static HevcWeights Read(ref HevcBitReader reader, ReadOnlySpan<int> active, bool hasChroma)
    {
        uint luma = reader.Ue("luma_log2_weight_denom");
        if (luma > 7)
            throw Malformed("luma_log2_weight_denom is above 7");
        int chroma = 0;
        if (hasChroma)
        {
            chroma = (int)luma + reader.Se("delta_chroma_log2_weight_denom");
            if (chroma is < 0 or > 7)
                throw Malformed("ChromaLog2WeightDenom is outside 0 to 7");
        }

        var weights = new HevcWeights((int)luma, chroma);
        for (int list = 0; list < active.Length; list++)
            weights.ReadList(ref reader, list, active[list], hasChroma);
        return weights;
    }

    private void ReadList(ref HevcBitReader reader, int list, int active, bool hasChroma)
    {
        Span<bool> hasLumaWeight = stackalloc bool[MostIndexes];
        Span<bool> hasChromaWeight = stackalloc bool[MostIndexes];
        hasChromaWeight.Clear();
        for (int i = 0; i < active; i++)
            hasLumaWeight[i] = reader.Flag("luma_weight_flag[i]");
        for (int i = 0; hasChroma && i < active; i++)
            hasChromaWeight[i] = reader.Flag("chroma_weight_flag[i]");
        for (int i = 0; i < active; i++)
        {
            Span<(int, int)> factors = _factors.AsSpan(((list * MostIndexes) + i) * Components, Components);
            factors[0] = (1 << LumaDenominator, 0);
            factors[1] = factors[2] = (1 << ChromaDenominator, 0);
            if (hasLumaWeight[i])
            {
                int delta = Within(reader.Se("delta_luma_weight[i]"), HalfRange, "delta_luma_weight");
                factors[0] = ((1 << LumaDenominator) + delta, Within(reader.Se("luma_offset[i]"), HalfRange, "luma_offset"));
            }

            for (int c = 1; hasChromaWeight[i] && c < Components; c++)
            {
                int delta = Within(reader.Se("delta_chroma_weight[i][j]"), HalfRange, "delta_chroma_weight");
                int weight = (1 << ChromaDenominator) + delta;
                int coded = Within(reader.Se("delta_chroma_offset[i][j]"), 4 * HalfRange, "delta_chroma_offset");
                int offset = HalfRange + coded - ((HalfRange * weight) >> ChromaDenominator);
                factors[c] = (weight, Math.Clamp(offset, -HalfRange, HalfRange - 1));
            }
        }
    }

    private static int Within(int value, int half, string name) =>
        value >= -half && value < half ? value : throw Malformed($"{name} is outside its range");

    private static MalformedFileException Malformed(string what) => new($"An HEVC prediction weight table's {what}.");
}
