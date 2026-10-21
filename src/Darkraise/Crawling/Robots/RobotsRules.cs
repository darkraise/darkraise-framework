using System.Globalization;

namespace Darkraise.Crawling.Robots;

public sealed record RobotsDecision(bool IsAllowed, TimeSpan? CrawlDelay, string MatchedGroup);

public sealed class RobotsRules
{
    private readonly IReadOnlyList<RobotsGroup> _groups;

    private RobotsRules(IReadOnlyList<RobotsGroup> groups)
    {
        _groups = groups;
    }

    public static RobotsRules Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var groups = new List<RobotsGroup>();
        var agents = new List<string>();
        var rules = new List<RobotsRule>();
        TimeSpan? crawlDelay = null;
        var hasDirectives = false;

        void CompleteGroup()
        {
            if (agents.Count > 0)
                groups.Add(new RobotsGroup(agents.ToArray(), rules.ToArray(), crawlDelay));
            agents.Clear();
            rules.Clear();
            crawlDelay = null;
            hasDirectives = false;
        }

        foreach (var sourceLine in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = sourceLine;
            var commentIndex = line.IndexOf('#');
            if (commentIndex >= 0)
                line = line[..commentIndex];
            line = line.Trim();

            if (line.Length == 0)
            {
                if (agents.Count > 0 && hasDirectives)
                    CompleteGroup();
                continue;
            }

            var separator = line.IndexOf(':');
            if (separator <= 0)
                continue;

            var directive = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (directive.Equals("user-agent", StringComparison.OrdinalIgnoreCase))
            {
                if (agents.Count > 0 && hasDirectives)
                    CompleteGroup();
                if (value.Length > 0)
                    agents.Add(value);
                continue;
            }

            if (agents.Count == 0)
                continue;

            if (directive.Equals("allow", StringComparison.OrdinalIgnoreCase))
            {
                hasDirectives = true;
                if (value.Length > 0)
                    rules.Add(new RobotsRule(value, IsAllowed: true));
                continue;
            }

            if (directive.Equals("disallow", StringComparison.OrdinalIgnoreCase))
            {
                hasDirectives = true;
                if (value.Length > 0)
                    rules.Add(new RobotsRule(value, IsAllowed: false));
                continue;
            }

            if (directive.Equals("crawl-delay", StringComparison.OrdinalIgnoreCase))
            {
                hasDirectives = true;
                if (
                    decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds)
                    && seconds >= 0m
                )
                    crawlDelay = TimeSpan.FromSeconds((double)seconds);
            }
        }

        if (agents.Count > 0)
            CompleteGroup();

        return new RobotsRules(groups);
    }

    public RobotsDecision Evaluate(Uri uri, string userAgent)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentException.ThrowIfNullOrWhiteSpace(userAgent);

        var selected = _groups
            .Select(group => new { Group = group, MatchLength = group.MatchLength(userAgent) })
            .Where(match => match.MatchLength >= 0)
            .OrderByDescending(match => match.MatchLength)
            .FirstOrDefault();

        if (selected is null)
            return new RobotsDecision(true, null, string.Empty);

        var pathAndQuery = uri.PathAndQuery;
        var rule = selected
            .Group.Rules.Where(candidate => pathAndQuery.StartsWith(candidate.Path, StringComparison.Ordinal))
            .OrderByDescending(candidate => candidate.Path.Length)
            .ThenByDescending(candidate => candidate.IsAllowed)
            .FirstOrDefault();

        return new RobotsDecision(rule?.IsAllowed ?? true, selected.Group.CrawlDelay, selected.Group.DescribeMatch(userAgent));
    }

    private sealed record RobotsRule(string Path, bool IsAllowed);

    private sealed record RobotsGroup(IReadOnlyList<string> Agents, IReadOnlyList<RobotsRule> Rules, TimeSpan? CrawlDelay)
    {
        public int MatchLength(string userAgent)
        {
            var matchLength = -1;
            foreach (var agent in Agents)
            {
                if (agent == "*")
                    matchLength = Math.Max(matchLength, 0);
                else if (userAgent.StartsWith(agent, StringComparison.OrdinalIgnoreCase))
                    matchLength = Math.Max(matchLength, agent.Length);
            }
            return matchLength;
        }

        public string DescribeMatch(string userAgent) =>
            Agents
                .Where(agent => agent == "*" || userAgent.StartsWith(agent, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(agent => agent == "*" ? 0 : agent.Length)
                .First();
    }
}
