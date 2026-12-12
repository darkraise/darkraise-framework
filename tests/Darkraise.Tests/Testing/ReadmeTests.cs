using System.Globalization;
using System.Text.RegularExpressions;
using Darkraise.Tests.Testing.Census;
using Darkraise.Tests.Testing.Containment;
using Diagnostics = Darkraise.Testing.Generators.Diagnostics;

namespace Darkraise.Tests.Testing;

public sealed class ReadmeTests
{
    private static readonly string[] Readme = File.ReadAllLines(
        Path.Combine(CallSiteCensus.RepositoryRoot(), "src", "Darkraise.Testing", "README.md")
    );

    [Fact]
    public void Each_sample_is_a_test_body()
    {
        string[] source = File.ReadAllLines(
            Path.Combine(CallSiteCensus.RepositoryRoot(), "tests", "Darkraise.Testing.Fixture", "ReadmeSamples.cs")
        );
        List<string> names = [];
        for (int i = 0; i < Readme.Length; i++)
        {
            Match marker = Regex.Match(Readme[i], @"^<!-- sample: ([\w-]+) -->$");
            if (!marker.Success)
                continue;
            string name = marker.Groups[1].Value;
            names.Add(name);
            Assert.Equal("```csharp", Readme[i + 1]);
            int close = Array.IndexOf(Readme, "```", i + 2);
            Assert.True(close > 0, $"the sample {name} has no closing fence");

            int start = Array.FindIndex(source, line => line.Trim() == "// README:" + name);
            Assert.True(start >= 0, $"ReadmeSamples.cs has no README:{name} marker");
            int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
            Assert.Equal(Dedent(source[(start + 1)..end]), Dedent(Readme[(i + 2)..close]));
        }

        Assert.Superset(
            new HashSet<string>(["fact", "inline-data", "member-data", "skip", "lifetime"]),
            new HashSet<string>(names)
        );
    }

    [Fact]
    public void The_samples_run()
    {
        FixtureResult result = FixtureProcess.Run(["--trait", "Kind=readme"], TimeSpan.FromSeconds(60));

        Assert.Equal(0, result.ExitCode);
        Match line = Regex.Match(result.Output, @"^result: (\d+) passed, 0 failed", RegexOptions.Multiline);
        Assert.True(line.Success, result.Output);
        Assert.InRange(int.Parse(line.Groups[1].Value, CultureInfo.InvariantCulture), 5, int.MaxValue);
    }

    [Fact]
    public void The_readme_lists_every_diagnostic()
    {
        string[] rows = [.. TableRows(Section("## Diagnostics")).Select(cells => cells[0].Trim('`'))];

        Assert.Equal(
            Diagnostics
                .All.Concat(new Darkraise.Testing.Generators.AsyncAssertionAnalyzer().SupportedDiagnostics)
                .Select(descriptor => descriptor.Id)
                .Order(StringComparer.Ordinal),
            rows
        );
    }

    [Fact]
    public void The_readme_states_the_command_line()
    {
        string[] section = Section("## Command line");
        string text = string.Join("\n", section);
        string[] options =
        [
            "--id",
            "--explicit",
            "--fail-fast",
            "--exclude",
            "--filter",
            "--trait",
            "--not-trait",
            "--list",
            "--workers",
            "--timeout",
            "--results",
            "--junit",
            "--journal",
            "--report-from",
            "--minimum-expected-tests",
            "--shard",
            "--verbose",
            "--help",
        ];
        Assert.All(options, option => Assert.Contains("`" + option, text, StringComparison.Ordinal));

        string[] codes =
        [
            .. TableRows(section)
                .Where(cells => cells[0] == "Exit code" || Regex.IsMatch(cells[0], @"^\d$"))
                .Select(cells => cells[0]),
        ];
        Assert.Equal(["Exit code", "2", "4", "1", "5", "3", "0"], codes);
    }

    private static string[] Section(string heading)
    {
        int start = Array.IndexOf(Readme, heading);
        Assert.True(start >= 0, $"the README has no {heading} section");
        int end = Array.FindIndex(Readme, start + 1, line => line.StartsWith("## ", StringComparison.Ordinal));
        return Readme[(start + 1)..(end < 0 ? Readme.Length : end)];
    }

    // Every table row of the lines, header and separator rows left out, as its trimmed cells.
    private static IEnumerable<string[]> TableRows(string[] lines) =>
        lines
            .Where(line => line.StartsWith('|') && !line.StartsWith("|---", StringComparison.Ordinal))
            .Select(line => line.Trim('|').Split('|').Select(cell => cell.Trim()).ToArray())
            .Where(cells => cells[0] is not ("Id" or "Option" or "Line"));

    // The common indentation and the blank lines at either end removed: csharpier keeps a blank line between a member
    // and the end marker after it.
    private static string[] Dedent(string[] lines)
    {
        int indent = lines.Where(line => line.Trim().Length > 0).Select(line => line.Length - line.TrimStart().Length).Min();
        string[] text = [.. lines.Select(line => line.Trim().Length == 0 ? "" : line[indent..].TrimEnd())];
        int first = Array.FindIndex(text, line => line.Length > 0);
        int last = Array.FindLastIndex(text, line => line.Length > 0);
        return text[first..(last + 1)];
    }
}
