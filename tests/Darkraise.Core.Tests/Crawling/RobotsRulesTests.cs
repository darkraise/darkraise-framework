using Darkraise.Crawling.Robots;

namespace Darkraise.Tests.Crawling;

public sealed class RobotsRulesTests
{
    [Fact]
    public void Evaluate_UsesSpecificAgentThenLongestPathRule()
    {
        var rules = RobotsRules.Parse(
            """
            User-agent: *
            Disallow: /download
            Crawl-delay: 3

            User-agent: Darkbrary
            Allow: /story.php
            Disallow: /story.php?chapter=
            Crawl-delay: 5
            """
        );

        Assert.True(rules.Evaluate(new Uri("https://isach.info/story.php?story=title"), "Darkbrary/1.0").IsAllowed);
        Assert.False(rules.Evaluate(new Uri("https://isach.info/story.php?chapter=0001&story=title"), "Darkbrary/1.0").IsAllowed);
        Assert.Equal(
            TimeSpan.FromSeconds(5),
            rules.Evaluate(new Uri("https://isach.info/search.php?search=test"), "Darkbrary/1.0").CrawlDelay
        );
    }

    [Fact]
    public void Evaluate_UsesWildcardAndAllowsWhenNoPathRuleMatches()
    {
        var rules = RobotsRules.Parse(
            """
            User-agent: *
            Disallow: /download
            Crawl-delay: 3
            """
        );

        var decision = rules.Evaluate(new Uri("https://isach.info/story.php?story=title"), "Darkbrary/1.0");

        Assert.True(decision.IsAllowed);
        Assert.Equal(TimeSpan.FromSeconds(3), decision.CrawlDelay);
        Assert.Equal("*", decision.MatchedGroup);
    }
}
