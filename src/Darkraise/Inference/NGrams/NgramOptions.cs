namespace Darkraise.Inference.NGrams;

/// <summary>How a model is counted and estimated.</summary>
public sealed record NgramOptions
{
    /// <summary>The longest sequence, from 2 to 16. The default is 3; 5 to 7 suit characters.</summary>
    public int Order { get; init; } = 3;

    /// <summary>What is counted. The default is words.</summary>
    public NgramUnit Unit { get; init; } = NgramUnit.Word;

    /// <summary>
    /// How often a sequence of each length must occur to be kept, beginning with a single unit. The last number counts for all
    /// longer ones too, and none may be smaller than the one before it. Empty, the default, keeps everything.
    /// </summary>
    public IReadOnlyList<int> MinimumCounts { get; init; } = [];

    /// <summary>
    /// Uses fixed discounts for a length whose counts do not give any, instead of failing. A model of characters needs it nearly
    /// always, because a language has few of them.
    /// </summary>
    public bool AllowFallbackDiscounts { get; init; }

    /// <summary>
    /// The most different sequences that are counted, those of every length and those that <see cref="MinimumCounts"/> drops
    /// included. Each needs up to 100 bytes while the model is built.
    /// </summary>
    public long MaxNgrams { get; init; } = 50_000_000;
}
