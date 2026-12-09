using Darkraise.Testing.Running;

namespace Darkraise.Tests.Remote.Servers;

// CI runs the RemoteServer trait as its own suites and counts everything else against a fixed floor, so a test that needs
// a server must be in the Behaviour namespace and carry the trait, and nothing else may.
public sealed class RemoteServerTraitTests
{
    private const string Namespace = "Darkraise.Tests.Remote.Behaviour.";
    private static readonly TimeSpan MaximumTimeout = TimeSpan.FromSeconds(60);

    [Fact]
    public void Only_the_behaviour_namespace_carries_the_trait()
    {
        IReadOnlyList<string> violations = Violations(DarkraiseTestRegistry.Build());

        Assert.True(violations.Count == 0, string.Join("\n", violations));
    }

    [Fact]
    public void The_rule_reports_each_misplaced_case()
    {
        TestCase[] cases =
        [
            new()
            {
                Id = "Darkraise.Tests.Remote.Servers.X.Outside",
                Traits = [new("Category", "RemoteServer")],
                Body = _ => ValueTask.CompletedTask,
            },
            new()
            {
                Id = Namespace + "X.Untagged",
                Resources = ["RemoteServers"],
                Timeout = TimeSpan.FromSeconds(60),
                Body = _ => ValueTask.CompletedTask,
            },
            new()
            {
                Id = Namespace + "X.Unbounded",
                Traits = [new("Category", "RemoteServer")],
                Resources = ["RemoteServers"],
                Body = _ => ValueTask.CompletedTask,
            },
            new()
            {
                Id = Namespace + "X.Good",
                Traits = [new("Category", "RemoteServer")],
                Resources = ["RemoteServers"],
                Timeout = TimeSpan.FromSeconds(60),
                Body = _ => ValueTask.CompletedTask,
            },
        ];

        IReadOnlyList<string> violations = Violations(cases);

        Assert.Equal(3, violations.Count);
        Assert.Contains(violations, v => v.StartsWith("Darkraise.Tests.Remote.Servers.X.Outside:", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.StartsWith(Namespace + "X.Untagged:", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.StartsWith(Namespace + "X.Unbounded:", StringComparison.Ordinal));
    }

    internal static IReadOnlyList<string> Violations(IEnumerable<TestCase> cases)
    {
        List<string> violations = [];
        foreach (TestCase testCase in cases)
        {
            bool tagged = testCase.Traits.Any(t => t.Key == "Category" && t.Value == "RemoteServer");
            if (!testCase.Id.StartsWith(Namespace, StringComparison.Ordinal))
            {
                if (tagged)
                    violations.Add($"{testCase.Id}: carries Category=RemoteServer outside {Namespace}");
                continue;
            }
            if (!tagged)
                violations.Add($"{testCase.Id}: missing Category=RemoteServer");
            if (!testCase.Resources.Contains("RemoteServers"))
                violations.Add($"{testCase.Id}: not in the RemoteServers collection");
            if (testCase.Timeout is not { } timeout || timeout <= TimeSpan.Zero || timeout > MaximumTimeout)
                violations.Add($"{testCase.Id}: needs a timeout above 0 and at most 60 s");
        }
        return violations;
    }
}
