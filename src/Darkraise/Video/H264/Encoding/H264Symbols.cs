using System.Runtime.CompilerServices;

namespace Darkraise.Video.H264.Encoding;

/// <summary>Takes the values that a macroblock is told by, each 0 or 1.</summary>
internal interface IH264Symbols
{
    /// <summary>Takes a value that is as likely as its context says.</summary>
    void Add(int context, int value);

    /// <summary>Takes a value that is as often 0 as 1.</summary>
    void AddEven(int value);

    /// <summary>Says whether samples follow as they are.</summary>
    void AddPlain(bool isPlain);

    /// <summary>Takes samples as they are.</summary>
    void AddSamples(ReadOnlySpan<short> samples);
}

/// <summary>Sums what values cost, in 1/512 of a bit.</summary>
internal struct H264SymbolCosts(byte[] contexts) : IH264Symbols
{
    internal const int Bit = 512;

    // By the state, whose lowest bit says which value is likelier: first what that costs, and then the other.
    private static readonly ushort[] s_costs = MakeCosts();

    internal int Sum { get; private set; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(int context, int value) => Sum += s_costs[contexts[context] ^ value];

    public void AddEven(int value) => Sum += Bit;

    // What never comes costs next to nothing to deny.
    public readonly void AddPlain(bool isPlain) { }

    public void AddSamples(ReadOnlySpan<short> samples) => Sum += samples.Length * 8 * Bit;

    /// <summary>Tells what a value costs in a state.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int CostOf(byte state, int value) => s_costs[state ^ value];

    private static ushort[] MakeCosts()
    {
        const int States = 64;
        // Each state is as much less likely than the one before (9.3.1.2).
        double less = Math.Pow(0.01875 / 0.5, 1.0 / (States - 1));
        var costs = new ushort[2 * States];
        for (int state = 0; state < States; state++)
        {
            double other = 0.5 * Math.Pow(less, state);
            costs[2 * state] = (ushort)Math.Round(-Math.Log2(1 - other) * Bit);
            costs[2 * state + 1] = (ushort)Math.Round(-Math.Log2(other) * Bit);
        }

        return costs;
    }
}

/// <summary>Learns from values without writing them.</summary>
internal readonly struct H264SymbolLearner(byte[] contexts) : IH264Symbols
{
    public void Add(int context, int value)
    {
        ref byte state = ref contexts[context];
        state = (state & 1) == value ? H264Arithmetic.AfterUsual(state) : H264Arithmetic.AfterOther(state);
    }

    public void AddEven(int value) { }

    public void AddPlain(bool isPlain) { }

    public void AddSamples(ReadOnlySpan<short> samples) { }
}

/// <summary>Writes values.</summary>
internal readonly struct H264WrittenSymbols(H264ArithmeticWriter writer) : IH264Symbols
{
    public void Add(int context, int value) => writer.Write(context, value);

    public void AddEven(int value) => writer.WriteEven(value);

    public void AddPlain(bool isPlain) => writer.WriteEnd(isPlain);

    public void AddSamples(ReadOnlySpan<short> samples) => writer.WriteSamples(samples);
}
