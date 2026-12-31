namespace Darkraise.Llm;

/// <summary>The tokens of one request or of several, counted alike for every provider.</summary>
public sealed record TokenUsage
{
    /// <summary>All tokens of the prompt, those from and for the cache included.</summary>
    public long InputTokens { get; init; }

    /// <summary>The part of <see cref="InputTokens"/> that was read from the cache.</summary>
    public long CacheReadTokens { get; init; }

    /// <summary>The part of <see cref="InputTokens"/> that was written to the cache.</summary>
    public long CacheWriteTokens { get; init; }

    /// <summary>All generated tokens, reasoning included.</summary>
    public long OutputTokens { get; init; }

    /// <summary>The part of <see cref="OutputTokens"/> that was reasoning; 0 when the provider does not say.</summary>
    public long ReasoningTokens { get; init; }

    /// <summary>Adds two usages of which either may be unknown.</summary>
    internal static TokenUsage? Sum(TokenUsage? left, TokenUsage? right) =>
        left is null ? right
        : right is null ? left
        : left + right;

    /// <summary>Adds two usages.</summary>
    public static TokenUsage operator +(TokenUsage left, TokenUsage right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new TokenUsage
        {
            InputTokens = left.InputTokens + right.InputTokens,
            CacheReadTokens = left.CacheReadTokens + right.CacheReadTokens,
            CacheWriteTokens = left.CacheWriteTokens + right.CacheWriteTokens,
            OutputTokens = left.OutputTokens + right.OutputTokens,
            ReasoningTokens = left.ReasoningTokens + right.ReasoningTokens,
        };
    }
}
