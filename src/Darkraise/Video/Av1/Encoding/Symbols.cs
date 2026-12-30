using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Rd;

namespace Darkraise.Video.Av1.Encoding;

/// <summary>Takes the symbols of a tile in the order in which they are written.</summary>
internal interface ISymbols
{
    /// <summary>Takes a symbol.</summary>
    /// <param name="value">Which it is.</param>
    /// <param name="odds">The odds of all.</param>
    /// <param name="count">How many there are.</param>
    void Add(int value, Span<ushort> odds, int count);

    /// <summary>Takes bits that are as likely 0 as 1.</summary>
    void AddBits(int value, int count);
}

/// <summary>Writes symbols, and changes their odds.</summary>
internal readonly struct SymbolWriter(RangeEncoder writer) : ISymbols
{
    public void Add(int value, Span<ushort> odds, int count) => writer.WriteSymbol(value, odds, count);

    public void AddBits(int value, int count) => writer.WriteLiteral((uint)value, count);
}

/// <summary>Adds up what symbols cost, in 1/512 of a bit.</summary>
internal struct SymbolCosts : ISymbols
{
    /// <summary>What a bit costs.</summary>
    internal const int Bit = 512;

    private static readonly ushort[] Costs = MakeCosts();

    internal int Sum { get; private set; }

    public void Add(int value, Span<ushort> odds, int count) => Sum += CostOf(value, odds);

    public void AddBits(int value, int count) => Sum += Bit * count;

    internal static int CostOf(int value, ReadOnlySpan<ushort> odds) =>
        Costs[(value > 0 ? odds[value - 1] : Cdf.ProbabilityTop) - odds[value] >> 3];

    private static ushort[] MakeCosts()
    {
        var costs = new ushort[(Cdf.ProbabilityTop >> 3) + 1];
        for (int i = 0; i < costs.Length; i++)
            costs[i] = (ushort)CostTables.CostSymbol(Math.Max(8 * i, 4));
        return costs;
    }
}
