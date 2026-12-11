using Darkraise.Crawling.Models;
using Darkraise.Crawling.Policy;

namespace Darkraise.Tests.Crawling;

public sealed class CrawlPolicyTests
{
    [Theory]
    [InlineData("https://isach.info/search/story_result.php?search=test", true)]
    [InlineData("http://isach.info/search/story_result.php?search=test", false)]
    [InlineData("https://other.example/story", false)]
    [InlineData("https://isach.info:8443/story", false)]
    [InlineData("https://127.0.0.1/story", false)]
    [InlineData("https://user:pass@isach.info/story", false)]
    public void ValidateRequest_ReturnsExpectedPolicyDecision(string rawUri, bool expected)
    {
        var policy = CrawlPolicy.Create(["isach.info"], userAgent: "Darkbrary/1.0");

        var result = policy.ValidateRequest(new CrawlRequest("search", new Uri(rawUri), CrawlExpectedContent.Html));

        Assert.Equal(expected, result.IsAllowed);
    }

    [Fact]
    public void Create_RejectsUnsafeBodyAndRedirectLimits()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CrawlPolicy.Create(["isach.info"], "Darkbrary/1.0", maxBodyBytes: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => CrawlPolicy.Create(["isach.info"], "Darkbrary/1.0", maxRedirects: -1));
    }
}
