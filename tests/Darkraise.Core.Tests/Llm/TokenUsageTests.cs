using Darkraise.Llm;

namespace Darkraise.Tests.Llm;

public sealed class TokenUsageTests
{
    [Fact]
    public void Plus_AddsEachCount()
    {
        var first = new TokenUsage
        {
            InputTokens = 1,
            CacheReadTokens = 20,
            CacheWriteTokens = 300,
            OutputTokens = 4000,
            ReasoningTokens = 50000,
        };
        var second = new TokenUsage
        {
            InputTokens = 2,
            CacheReadTokens = 30,
            CacheWriteTokens = 400,
            OutputTokens = 5000,
            ReasoningTokens = 60000,
        };

        var sum = first + second;

        var expected = new TokenUsage
        {
            InputTokens = 3,
            CacheReadTokens = 50,
            CacheWriteTokens = 700,
            OutputTokens = 9000,
            ReasoningTokens = 110000,
        };
        Assert.Equal(expected, sum);
        Assert.Equal(first, first + new TokenUsage());
    }
}
