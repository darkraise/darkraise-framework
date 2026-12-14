using System.Text.RegularExpressions;
using Darkraise.Tests.Testing.Census;

namespace Darkraise.Tests;

public sealed class ManualClockGuardTests
{
    [Fact]
    public void The_test_assembly_has_one_manual_time_provider() =>
        Assert.Equal(new[] { typeof(ManualClock) }, ManualTimeProviders(typeof(ManualClockGuardTests).Assembly));

    internal static IEnumerable<Type> ManualTimeProviders(System.Reflection.Assembly assembly)
    {
        // The testing framework's own tests check the runner's clock readings one by one, with clocks that step on each
        // reading, and the timeout tests with a clock whose timers never fire; those are named here, so any other copy
        // of ManualClock still fails.
        string[] steppingClocks =
        [
            "Darkraise.Tests.Testing.Running.ConsoleLineTests+QuarterClock",
            "Darkraise.Tests.Testing.Running.ConsoleLineTests+CountingClock",
            "Darkraise.Tests.Testing.Reporting.JournalTests+QuarterClock",
            "Darkraise.Tests.Testing.Running.TimeoutTests+DeferredClock",
        ];
        return assembly
            .GetTypes()
            .Where(t => t.IsSubclassOf(typeof(TimeProvider)))
            .Where(t => !steppingClocks.Contains(t.FullName));
    }

    [Fact]
    public void The_framework_host_declares_one_manual_time_provider()
    {
        string root = CallSiteCensus.RepositoryRoot();
        string host = Path.Combine(root, "tests", "Darkraise.Core.Tests");
        List<(string Path, string Text)> sources = [];
        foreach (string file in Directory.EnumerateFiles(host, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
            if (relative.Split('/').Any(part => part is "bin" or "obj"))
                continue;
            sources.Add((relative, File.ReadAllText(file)));
        }

        Assert.NotEmpty(sources);
        Assert.Empty(ForeignClocks(sources));
    }

    [Fact]
    public void ForeignClocks_reports_a_second_provider()
    {
        Assert.Equal(
            ["x/OtherClock.cs: OtherClock"],
            ForeignClocks([("x/OtherClock.cs", "internal sealed class OtherClock : TimeProvider { }")])
        );
        Assert.Equal(
            ["tests/Darkraise.Core.Tests/Net/ManualClock.cs: ManualClock"],
            ForeignClocks([
                ("tests/Darkraise.Core.Tests/Net/ManualClock.cs", "internal sealed class ManualClock : TimeProvider { }"),
            ])
        );
        Assert.Empty(ForeignClocks([(HostClockPath, "public sealed class ManualClock : TimeProvider { }")]));
    }

    private const string HostClockPath = "tests/Darkraise.Core.Tests/ManualClock.cs";

    internal static IReadOnlyList<string> ForeignClocks(IEnumerable<(string Path, string Text)> sources)
    {
        Regex declaration = new(@"\bclass\s+(?<name>\w+)(?:<[^>]*>)?(?:\s*\([^)]*\))?\s*:\s*(?<bases>[^{;]*)");
        List<string> foreign = [];
        foreach ((string path, string text) in sources)
        {
            foreach (Match match in declaration.Matches(text))
            {
                string name = match.Groups["name"].Value;
                bool timeProvider = match
                    .Groups["bases"]
                    .Value.Split(',')
                    .Any(baseType => Regex.IsMatch(baseType, @"(^|\.)\s*TimeProvider\s*$"));
                if (timeProvider && (name != "ManualClock" || path != HostClockPath))
                    foreign.Add($"{path}: {name}");
            }
        }
        return foreign;
    }
}
