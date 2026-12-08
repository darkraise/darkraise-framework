using System.Reflection;
using System.Text.RegularExpressions;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Resampling;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

[Trait("Category", "Conformance")]
public sealed partial class ResampleManifestGuardTests
{
    private const string ExcludedCaseTests = "tests/Darkraise.Tests/Imaging/Resampling/ResampleExcludedCaseTests.cs";

    [Fact]
    public void The_corpus_keeps_its_floor()
    {
        ResampleCorpus corpus = ResampleCorpus.Load();
        var cases = corpus.Cases.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var excluded = corpus.Excluded.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var problems = new List<string>();

        foreach (ResampleExcludedCase entry in corpus.Excluded)
        {
            if (!cases.ContainsKey(entry.Id))
                problems.Add($"excluded entry {entry.Id} names no case");
            if (string.IsNullOrWhiteSpace(entry.Reason))
                problems.Add($"excluded entry {entry.Id} has no reason");
        }

        var filled = new HashSet<(ResampleFilter, string)>();
        foreach (ResampleCase row in corpus.Cases.Where(c => !excluded.Contains(c.Id)))
        {
            filled.Add((row.Filter, ScaleClass(row)));
            filled.Add((row.Filter, ResampleCorpus.Format(row.Format).AlphaMode.ToString()));
        }
        string[] floor =
        [
            "down",
            "up",
            "anisotropic",
            nameof(AlphaMode.None),
            nameof(AlphaMode.Straight),
            nameof(AlphaMode.Premultiplied),
        ];
        foreach (ResampleFilter filter in Enum.GetValues<ResampleFilter>())
        foreach (string wanted in floor)
            if (!filled.Contains((filter, wanted)))
                problems.Add($"{filter} has no compared case of the class {wanted}");

        var covered = CoveredByAFact(problems);
        foreach (string id in excluded.Order(StringComparer.Ordinal))
            if (!covered.Contains(id))
                problems.Add($"no [Fact] of {nameof(ResampleExcludedCaseTests)} carries '// excluded: {id}'");
        foreach (string id in covered.Order(StringComparer.Ordinal))
            if (!excluded.Contains(id))
                problems.Add($"{ExcludedCaseTests} names {id}, which cases.json does not exclude");

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    // Both axes reduced is down, both enlarged is up, and one of each is anisotropic.
    private static string ScaleClass(ResampleCase row)
    {
        int across = row.TargetSize.Width.CompareTo(row.SourceSize.Width);
        int down = row.TargetSize.Height.CompareTo(row.SourceSize.Height);
        return (across, down) switch
        {
            (<= 0, <= 0) => "down",
            (>= 0, >= 0) => "up",
            _ => "anisotropic",
        };
    }

    // The ids of the "// excluded: <id>" comments that stand directly above a [Fact] method of the class.
    private static HashSet<string> CoveredByAFact(List<string> problems)
    {
        string repository = Path.GetFullPath(Path.Combine(VerificationAssets.LocateRoot(), "..", "..", ".."));
        string[] lines = File.ReadAllLines(Path.Combine(repository, ExcludedCaseTests.Replace('/', Path.DirectorySeparatorChar)));

        var covered = new HashSet<string>(StringComparer.Ordinal);
        var pending = new List<string>();
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (ExcludedComment().Match(line) is { Success: true } comment)
            {
                pending.Add(comment.Groups[1].Value);
                continue;
            }
            if (pending.Count == 0)
                continue;

            Match method = line == "[Fact]" && i + 1 < lines.Length ? FactMethod().Match(lines[i + 1]) : Match.Empty;
            MethodInfo? fact = method.Success ? typeof(ResampleExcludedCaseTests).GetMethod(method.Groups[1].Value) : null;
            if (fact?.GetCustomAttribute<FactAttribute>() is null)
                problems.Add($"{ExcludedCaseTests}:{i + 1}: the ids above ({pending[0]}, …) do not stand above a [Fact]");
            else
                covered.UnionWith(pending);
            pending.Clear();
        }
        return covered;
    }

    [GeneratedRegex(@"^// excluded: (\S+)$")]
    private static partial Regex ExcludedComment();

    [GeneratedRegex(@"^\s*public void (\w+)\(\)")]
    private static partial Regex FactMethod();
}
