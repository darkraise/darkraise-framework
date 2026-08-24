using Darkraise.Extensions;

namespace Darkraise.Tests.Extensions;

public class StringExtensionsTests
{
    [Fact]
    public void ReplaceTokens_KnownVariable_IsReplaced()
    {
        var result = "Hello {name}!".ReplaceTokens("{", "}", new Dictionary<string, object> { ["name"] = "Ada" });

        Assert.Equal("Hello Ada!", result);
    }

    [Fact]
    public void ReplaceTokens_UnknownVariable_IsPreservedVerbatim()
    {
        // Regression: unknown tokens used to lose their braces ({unknown} became "unknown").
        var result = "Hi {known} and {unknown}".ReplaceTokens("{", "}", new Dictionary<string, object> { ["known"] = 1 });

        Assert.Equal("Hi 1 and {unknown}", result);
    }

    [Fact]
    public void ReplaceTokens_DefaultBraces_Work()
    {
        var result = "{a}-{b}".ReplaceTokens(new Dictionary<string, object> { ["a"] = "x", ["b"] = "y" });

        Assert.Equal("x-y", result);
    }
}
